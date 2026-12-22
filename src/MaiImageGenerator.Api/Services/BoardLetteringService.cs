using System.Text.Json;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using Microsoft.EntityFrameworkCore;
using static MaiImageGenerator.Shared.Comics.BoardLetteringLayer;

namespace MaiImageGenerator.Api.Services;

public sealed class BoardLetteringService(MaiImageGeneratorDbContext db)
{
    public Task<GenerationDocument?> FindAsync(string ownerId, ProjectDocument project, Guid boardId, CancellationToken token)
    {
        if (!OwnsProject(ownerId, project))
            return Task.FromResult<GenerationDocument?>(null);

        var id = boardId.ToString("D");
        return db.Generations.WithPartitionKey(ownerId)
            .SingleOrDefaultAsync(board => board.OwnerId == ownerId && board.ProjectId == project.Id && board.Id == id, token);
    }

    public static BoardLetteringWorkspace? Read(string ownerId, ProjectDocument project, GenerationDocument board)
    {
        if (!OwnsProject(ownerId, project) || board.OwnerId != ownerId || board.ProjectId != project.Id)
            return null;

        var snapshot = board.InputSnapshot;
        var approval = snapshot?.StoryboardApproval;
        var count = board.Panels.Count;
        if (count is < 1 or > 8 || board.Panels.Select(panel => panel.Number).Distinct().Count() != count ||
            board.Panels.Any(panel => panel.Number < 1))
            throw new InvalidDataException("This board has invalid panel identities.");

        if (snapshot is not null && (snapshot.RunId != board.Id ||
            !snapshot.Panels.Select(panel => panel.Number).SequenceEqual(board.Panels.Select(panel => panel.Number))))
            throw new InvalidDataException("This board does not match its saved panel layout.");

        // The composer assigns slots in persisted panel-list order, not by the number on the slot.
        var layout = snapshot is null ? BoardTemplateDefinitions.Resolve(board.Template, count) :
            BoardInputVersions.ResolveLayout(snapshot, count);
        var source = ReadJson<FrozenLetteringSource>(board.LetteringSourceJson);
        if (source is not null && (approval is null || source.ApprovalId != approval.ApprovalId ||
            source.SchemaVersion != CurrentSchemaVersion || source.TextSafeAreas?.Any(area =>
                area.Value is null || !area.Value.FitsPanel() || !board.Panels.Any(panel => panel.Number == area.Key)) == true))
            throw new InvalidDataException("The saved lettering source does not match the board approval.");

        BoardLetteringPanel[] panels = board.Panels.Select((panel, index) => new BoardLetteringPanel(
            panel.Number, approval?.Placements[index].PanelId, layout.Slots[index],
            source?.Speakers.GetValueOrDefault(panel.Number) ?? [],
            source?.TextSafeAreas?.GetValueOrDefault(panel.Number))).ToArray();
        var layer = ReadLayer(board);
        if (layer is not null && (layer.SchemaVersion != CurrentSchemaVersion || layer.Revision < 1 ||
            FindError(layer.Blocks, panels) is not null))
            throw new InvalidDataException("This board uses an unsupported or invalid saved lettering layer.");

        return new(CurrentSchemaVersion, layout.Rows, layout.Columns, panels, layer,
            source?.Status ?? BoardLetteringImportStatus.Unavailable, source?.Blocks ?? []);
    }

    public async Task<BoardLetteringLayer?> SaveAsync(
        string ownerId, ProjectDocument project, GenerationDocument board, SaveBoardLetteringRequest request, CancellationToken token)
    {
        var workspace = Read(ownerId, project, board);
        if (workspace is null)
            return null;

        if (request.SchemaVersion != CurrentSchemaVersion || request.ExpectedRevision < 0)
            throw new ArgumentException("Unsupported lettering schema or invalid expected revision.");
        var revision = workspace.Layer?.Revision ?? 0;
        if (request.ExpectedRevision != revision || revision == int.MaxValue ||
            board.Status is GenerationStatus.Pending or GenerationStatus.Processing ||
            board.PendingCommandId is not null || board.CommandExecutionId is not null)
            throw new DbUpdateConcurrencyException();
        if (FindError(request.Blocks, workspace.Panels) is { } error)
            throw new ArgumentException(error);

        var layer = new BoardLetteringLayer(CurrentSchemaVersion, revision + 1, request.Blocks);
        var property = db.Entry(board).Property(item => item.LetteringLayerJson);
        var previous = property.CurrentValue;
        property.CurrentValue = JsonSerializer.Serialize(layer, JsonSerializerOptions.Web);
        try
        {
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            property.CurrentValue = previous;
            property.IsModified = false;
            throw;
        }
        return layer;
    }

    internal static string Capture(ProjectDocument project, ComicStoryboardDraft draft)
    {
        var approval = draft.Approval!;
        var script = ComicScriptStorage.Read(project);
        if (script is not { SchemaVersion: ComicScriptDraft.CurrentSchemaVersion } ||
            script.Revision != approval.ScriptRevision)
            throw new DbUpdateConcurrencyException();

        var sourcePanels = script.Scenes.SelectMany(scene => scene.Panels.Select(panel => (scene.Id, panel)))
            .ToDictionary(item => (item.Id, item.panel.Id), item => item.panel);
        var textSafeAreas = draft.Placements.OrderBy(placement => placement.Slot)
            .Select((placement, index) => (Number: index + 1, Area: placement.TextSafeArea))
            .Where(item => item.Area is not null)
            .ToDictionary(item => item.Number, item => item.Area!);
        var names = project.Characters.ToDictionary(character => character.Id, character => character.Name, StringComparer.Ordinal);
        var blocks = new List<BoardLetteringBlock>();
        var speakers = new Dictionary<int, IReadOnlyList<BoardLetteringSpeaker>>();
        var totalText = 0;
        for (var index = 0; index < approval.Placements.Count; index++)
        {
            var placement = approval.Placements[index];
            var lines = sourcePanels[(placement.SceneId, placement.PanelId)].Dialogue;
            if (lines is not { Count: > 0 })
                continue;

            if (lines.Count > MaxBlocksPerPanel || blocks.Count + lines.Count > MaxBlocks)
                return Serialize(BoardLetteringImportStatus.ExceedsLimits, [], []);

            var panelNumber = index + 1;
            var step = 920 / lines.Count;
            foreach (var line in lines.OrderBy(line => line.Order))
            {
                if (!ValidText(line.Text) || (totalText += line.Text.Length) > MaxTotalTextLength ||
                    line.SpeakerId.Length is < 1 or > 128 || !names.ContainsKey(line.SpeakerId))
                    return Serialize(BoardLetteringImportStatus.ExceedsLimits, [], []);

                var box = new LetteringBox(75, 40 + (line.Order - 1) * step, 850, step - 8);
                blocks.Add(new(Guid.NewGuid(), panelNumber, placement.PanelId, blocks.Count + 1,
                    LetteringKind.Speech, line.Text, box, LetteringFont.SansSerif, 40,
                    new(line.SpeakerId, 500, box.Y + box.Height)));
            }
            speakers[panelNumber] = lines.Select(line => line.SpeakerId).Distinct(StringComparer.Ordinal)
                .Select(id => new BoardLetteringSpeaker(id, names[id] is { Length: > 0 and <= 120 } name ? name : id))
                .ToArray();
        }

        return Serialize(blocks.Count > 0 ? BoardLetteringImportStatus.Ready : BoardLetteringImportStatus.Empty,
            blocks, speakers);

        string Serialize(BoardLetteringImportStatus status, IReadOnlyList<BoardLetteringBlock> sourceBlocks,
            Dictionary<int, IReadOnlyList<BoardLetteringSpeaker>> sourceSpeakers) =>
            JsonSerializer.Serialize(new FrozenLetteringSource(
                CurrentSchemaVersion, approval.ApprovalId, status, sourceBlocks, sourceSpeakers, textSafeAreas), JsonSerializerOptions.Web);
    }

    internal static BoardLetteringLayer? ReadLayer(GenerationDocument board) =>
        ReadJson<BoardLetteringLayer>(board.LetteringLayerJson);

    private static string? FindError(IReadOnlyList<BoardLetteringBlock>? blocks, IReadOnlyList<BoardLetteringPanel> panels)
    {
        if (blocks is null || blocks.Count > MaxBlocks)
            return $"Submit a list of up to {MaxBlocks} lettering blocks.";

        var panelCounts = new Dictionary<int, int>();
        var seen = new HashSet<Guid>();
        var totalText = 0;
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            if (block is null || block.Id == Guid.Empty || !seen.Add(block.Id) || block.Order != index + 1)
                return "Lettering blocks need unique IDs and consecutive reading order.";
            var panel = panels.SingleOrDefault(panel => panel.Number == block.PanelNumber);
            if (panel is null || panel.PanelId != block.PanelId)
                return "Each lettering block must identify a panel on this board.";
            var count = panelCounts[panel.Number] = panelCounts.GetValueOrDefault(panel.Number) + 1;
            if (count > MaxBlocksPerPanel)
                return $"Each panel supports at most {MaxBlocksPerPanel} lettering blocks.";
            if (!ValidText(block.Text) || (totalText += block.Text.Length) > MaxTotalTextLength)
                return $"Lettering needs nonblank text, up to {MaxTextLength} characters per block and {MaxTotalTextLength} per board.";
            if (!Enum.IsDefined(block.Kind) || !Enum.IsDefined(block.Font) ||
                block.FontSize is < MinFontSize or > MaxFontSize || block.Box is null || !block.Box.FitsPanel())
                return "Lettering needs a supported kind and font, a valid font size, and a box inside its panel.";
            if (block.Anchor is { } anchor &&
                (block.Kind != LetteringKind.Speech || anchor.X is < 0 or > PanelUnits || anchor.Y is < 0 or > PanelUnits ||
                 !panel.Speakers.Any(speaker => speaker.Id == anchor.SpeakerId)))
                return "A speaker anchor must be inside the panel and identify a speaker retained for that panel.";
        }
        return null;
    }

    private static bool ValidText(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= MaxTextLength &&
        !text.Any(value => char.IsControl(value) && value is not ('\r' or '\n' or '\t'));

    private static bool OwnsProject(string ownerId, ProjectDocument project) =>
        !string.IsNullOrWhiteSpace(ownerId) && project.OwnerId == ownerId &&
        project.Type == ProjectType.Comic && project.DeletionRequestedAt is null;

    private static T? ReadJson<T>(string? json) where T : class => json is null ? null :
        JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web) ??
        throw new InvalidDataException("A board lettering document is invalid.");

    private sealed record FrozenLetteringSource(int SchemaVersion, Guid ApprovalId, BoardLetteringImportStatus Status,
        IReadOnlyList<BoardLetteringBlock> Blocks, Dictionary<int, IReadOnlyList<BoardLetteringSpeaker>> Speakers,
        Dictionary<int, ComicStoryboardTextArea>? TextSafeAreas = null);
}
