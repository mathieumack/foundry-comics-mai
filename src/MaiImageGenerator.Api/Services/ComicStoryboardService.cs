using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Api.Services;

public sealed class ComicStoryboardService(MaiImageGeneratorDbContext dbContext)
{
    public static ComicStoryboardWorkspace? Read(ProjectDocument project)
    {
        var draft = project.ComicStoryboardJson is { } json
            ? JsonSerializer.Deserialize<ComicStoryboardDraft>(json, JsonSerializerOptions.Web)
            : null;
        var script = ProjectService.ReadComicScript(project);
        if (script is null && draft is null)
            return null;
        if (script is null || script.SchemaVersion != ComicScriptDraft.CurrentSchemaVersion ||
            script.Revision < 1 || !Enum.IsDefined(script.Brief.ReadingDirection) ||
            draft is not null && (draft.SchemaVersion != ComicStoryboardDraft.CurrentSchemaVersion || !Enum.IsDefined(draft.Template)))
            throw new DbUpdateConcurrencyException();

        var panels = script.Scenes.OrderBy(scene => scene.Order)
            .SelectMany(scene => scene.Panels.OrderBy(panel => panel.Order)
                .Select(panel => new ComicStoryboardSourcePanel(scene.Id, panel.Id, scene.Order, panel.Order, panel.Framing, panel.Dialogue,
                    VisualDescription(panel), panel.Characters.Select(character => character.CharacterId).ToArray())))
            .ToArray();
        var layouts = Enum.GetValues<BoardTemplate>().ToDictionary(template => template,
            template => ComicStoryboardLayouts.Resolve(template, panels.Length, script.Brief.ReadingDirection));
        var defaultTemplate = panels.Length switch
        {
            <= 3 => BoardTemplate.Storyline,
            <= 5 => BoardTemplate.Dynamic1,
            _ => BoardTemplate.Standard
        };
        var previouslyOmitted = draft?.OmittedPanelIds?.ToHashSet() ?? [];
        var retained = (draft?.Placements?.Where(panel => panel is not null).Select(panel => panel.PanelId) ?? [])
            .Union(panels.Select(panel => panel.PanelId).Where(id => !previouslyOmitted.Contains(id))).ToArray();

        return new(script.Revision, script.Brief.ReadingDirection, defaultTemplate, panels, layouts, retained, draft,
            ComicPacingService.Version(project, script.Revision, draft), ComicPacingService.CanUndo(project, script.Revision, draft));
    }

    public async Task<ComicStoryboardWorkspace> SaveAsync(
        ProjectDocument project, ComicStoryboardSaveRequest request, CancellationToken cancellationToken)
    {
        var workspace = Read(project);
        if (workspace is null || workspace.ScriptRevision != request.ScriptRevision ||
            (workspace.Draft?.Revision ?? 0) != request.Revision)
            throw new DbUpdateConcurrencyException();
        if (request.SchemaVersion != ComicStoryboardDraft.CurrentSchemaVersion ||
            !workspace.Layouts.TryGetValue(request.Template, out var layout))
            throw new ArgumentException("Unsupported storyboard schema or template.");

        var placements = request.Placements;
        var assigned = ValidatePlacements(workspace, layout, placements);

        var removed = workspace.RetainedPanelIds.Where(id => !assigned.Contains(id)).ToHashSet();
        ConfirmDiscards(removed, request.ConfirmedDiscardedPanelIds);

        var omitted = workspace.SourcePanels.Where(panel => !assigned.Contains(panel.PanelId)).Select(panel => panel.PanelId).ToArray();
        var saved = new ComicStoryboardDraft(request.SchemaVersion, checked(request.Revision + 1), workspace.ScriptRevision,
            request.Template, placements.OrderBy(panel => panel.Slot).ToArray(), omitted);
        project.ComicStoryboardJson = JsonSerializer.Serialize(saved, JsonSerializerOptions.Web);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        return Read(project)!;
    }

    public async Task<ComicStoryboardWorkspace> ApproveAsync(
        ProjectDocument project, ApproveComicStoryboardRequest request, CancellationToken cancellationToken)
    {
        var (workspace, draft) = ReadCurrent(project, request.ScriptRevision, request.StoryboardRevision);
        if (BoardSubmissionLease.IsActive(project, DateTimeOffset.UtcNow))
            throw new DbUpdateConcurrencyException();
        if (draft.Approval?.ApprovalId != request.PreviousApprovalId)
            throw new DbUpdateConcurrencyException();
        if (draft.Approval is { } current && draft.SubmittedApprovalId != current.ApprovalId)
            return workspace;

        var layout = workspace.Layouts[draft.Template];
        var approval = new ApprovedComicStoryboard
        {
            ApprovalId = Guid.NewGuid(),
            ApprovedAt = DateTimeOffset.UtcNow,
            ScriptRevision = draft.ScriptRevision,
            StoryboardRevision = draft.Revision,
            Template = draft.Template,
            ReadingDirection = workspace.ReadingDirection,
            Columns = layout.Columns,
            Rows = layout.Rows,
            Placements = GetPlacements(workspace, draft, layout)
        };
        var approved = draft with { Approval = approval, SubmittedApprovalId = null };
        Write(project, approved);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Read(project)!;
    }

    internal static HashSet<Guid> ValidatePlacements(ComicStoryboardWorkspace workspace, BoardTemplateDefinition layout,
        IReadOnlyList<ComicStoryboardPlacement> placements)
    {
        if (placements is not { Count: > 0 } || placements.Count > layout.Slots.Count)
            throw new ArgumentException("Map at least one panel and no more than the template can hold.");

        var sources = workspace.SourcePanels.ToDictionary(panel => panel.PanelId);
        HashSet<Guid> assigned = [];
        HashSet<int> usedSlots = [];
        foreach (var placement in placements)
        {
            if (placement is null || !sources.TryGetValue(placement.PanelId, out var source) || placement.SceneId != source.SceneId ||
                !assigned.Add(placement.PanelId) || placement.Slot < 1 || placement.Slot > layout.Slots.Count ||
                !usedSlots.Add(placement.Slot))
                throw new ArgumentException("Each placement must use a distinct slot and a distinct panel from the saved script.");
            if (placement.FramingNotes?.Length > ComicStoryboardDraft.MaxFramingLength ||
                placement.TextSafeArea?.FitsPanel() == false)
                throw new ArgumentException("Framing notes are too long or a text-safe area is outside its panel.");
        }
        return assigned;
    }

    internal static void ConfirmDiscards(HashSet<Guid> removed, IReadOnlyList<Guid>? confirmed)
    {
        if (confirmed is null || removed.Count != confirmed.Count || !removed.SetEquals(confirmed))
            throw new ArgumentException("Confirm exactly the panels that will be removed from the storyboard.");
    }

    internal static (ComicStoryboardDraft Draft, PanelRequest[] Panels) ResolveSubmission(
        ProjectDocument project, CreateGuidedBoardRequest request)
    {
        var (workspace, draft) = ReadCurrent(project, request.ScriptRevision, request.StoryboardRevision);
        if (draft.Approval is not { } approval || request.ApprovalId == Guid.Empty ||
            approval.ApprovalId != request.ApprovalId || draft.SubmittedApprovalId == approval.ApprovalId ||
            approval.ScriptRevision != draft.ScriptRevision || approval.StoryboardRevision != draft.Revision ||
            approval.Template != draft.Template || approval.ReadingDirection != workspace.ReadingDirection)
            throw new DbUpdateConcurrencyException();

        var layout = workspace.Layouts[draft.Template];
        if (approval.Columns != layout.Columns || approval.Rows != layout.Rows ||
            !approval.Placements.SequenceEqual(GetPlacements(workspace, draft, layout)))
            throw new DbUpdateConcurrencyException();

        var panels = ProjectService.ReadComicScript(project)!.Scenes.SelectMany(scene => scene.Panels)
            .ToDictionary(panel => panel.Id);
        var inputs = draft.Placements.OrderBy(panel => panel.Slot).Select(placement =>
        {
            var panel = panels[placement.PanelId];
            var visual = VisualDescription(panel);
            if (visual is null)
                throw new ArgumentException($"Storyboard slot {placement.Slot} needs a visual prompt, visible action or depicted instant in the script.");
            // These are visual fields only. Structured dialogue is frozen separately for lettering.
            var safeAreaHint = placement.TextSafeArea is { } area
                ? FormattableString.Invariant($"Keep a quiet, uncluttered area for lettering if possible: left {area.X}%, top {area.Y}%, width {area.Width}%, height {area.Height}% of the panel.")
                : null;
            const string textHint = "Create artwork only. Do not draw dialogue, lettering, captions, speech bubbles, or other text.";
            var prompt = string.Join("\n", new[] { visual, panel.Framing, placement.FramingNotes }
                .Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => text!.Trim()));
            if (prompt.Length + 1 + textHint.Length <= BoardContextBuilder.MaxPromptCharacters)
                prompt += "\n" + textHint;
            if (safeAreaHint is not null && prompt.Length + 1 + safeAreaHint.Length <= BoardContextBuilder.MaxPromptCharacters)
                prompt += "\n" + safeAreaHint;
            return new PanelRequest(prompt, panel.Characters.Select(character => character.CharacterId).Distinct().ToArray());
        }).ToArray();
        return (draft, inputs);
    }

    internal static void ConsumeApproval(ProjectDocument project, ComicStoryboardDraft approved) =>
        Write(project, approved with { SubmittedApprovalId = approved.Approval!.ApprovalId });

    private static void Write(ProjectDocument project, ComicStoryboardDraft draft)
    {
        project.ComicStoryboardJson = JsonSerializer.Serialize(draft, JsonSerializerOptions.Web);
        project.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static (ComicStoryboardWorkspace Workspace, ComicStoryboardDraft Draft) ReadCurrent(
        ProjectDocument project, int scriptRevision, int storyboardRevision)
    {
        var workspace = Read(project);
        if (project.Type != ProjectType.Comic || project.DeletionRequestedAt is not null ||
            workspace?.Draft is not { } draft || workspace.ScriptRevision != scriptRevision ||
            draft.ScriptRevision != scriptRevision || draft.Revision != storyboardRevision || draft.Revision < 1)
            throw new DbUpdateConcurrencyException();
        return (workspace, draft);
    }

    private static List<ApprovedComicPanel> GetPlacements(
        ComicStoryboardWorkspace workspace, ComicStoryboardDraft draft, BoardTemplateDefinition layout)
    {
        var sources = workspace.SourcePanels.ToDictionary(panel => panel.PanelId, panel => panel.SceneId);
        if (draft.Placements.Count is < 1 or > 8 ||
            draft.Placements.Select(panel => panel.Slot).Distinct().Count() != draft.Placements.Count ||
            draft.Placements.Select(panel => panel.PanelId).Distinct().Count() != draft.Placements.Count ||
            draft.Placements.Any(panel => panel.Slot < 1 || panel.Slot > layout.Slots.Count ||
                !sources.TryGetValue(panel.PanelId, out var sceneId) || panel.SceneId != sceneId))
            throw new DbUpdateConcurrencyException();

        return draft.Placements.OrderBy(panel => panel.Slot).Select(panel =>
        {
            var slot = layout.Slots[panel.Slot - 1];
            return new ApprovedComicPanel(panel.SceneId, panel.PanelId, panel.Slot, slot.Row, slot.Column, slot.ColumnSpan, slot.RowSpan);
        }).ToList();
    }

    private static string? VisualDescription(ComicScriptPanel panel) =>
        GetVisualSource(panel).Text is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    internal static (string Field, string? Text) GetVisualSource(ComicScriptPanel panel) =>
        !string.IsNullOrWhiteSpace(panel.ImagePrompt) ? ("imagePrompt", panel.ImagePrompt) :
        !string.IsNullOrWhiteSpace(panel.VisibleAction) ? ("visibleAction", panel.VisibleAction) :
        !string.IsNullOrWhiteSpace(panel.DepictedInstant) ? ("depictedInstant", panel.DepictedInstant) :
        ("visibleAction", panel.VisibleAction);
}
