using System.Text.Json;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Tests;

// Synthetic persisted shapes written by earlier releases, read through the real readers the Studio depends on.
// Projects must open unchanged; unsupported saved state must fail explicitly instead of being reset.
public sealed class LegacyProjectShapeTests
{
    private const string Owner = "legacy-owner";
    private static readonly Guid ProjectId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid SceneId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid FirstPanel = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid SecondPanel = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    // First-release script: no readingDirection, characters, dialogue, takeaway or storyPromise fields.
    private static readonly string OldScript = $$"""
        {"schemaVersion":1,"revision":1,
         "brief":{"idea":"Un robot trouve une clé","audience":"Tout public","genreTone":"Aventure","format":3,"targetPanelCount":3},
         "ending":"Le robot partage la clé.",
         "scenes":[{"id":"{{SceneId}}","order":1,"goal":"Trouver la clé",
           "panels":[{"id":"{{FirstPanel}}","order":1,"depictedInstant":"Le robot ramasse une clé","visibleAction":"Il se baisse"},
                     {"id":"{{SecondPanel}}","order":2}]}]}
        """;

    private static ProjectDocument Comic(Action<ProjectDocument>? configure = null)
    {
        var project = new ProjectDocument
        {
            Id = ProjectId.ToString("D"), OwnerId = Owner, Title = "Mon ancienne BD",
            CreatedAt = DateTimeOffset.Parse("2025-01-02T03:04:05Z"), UpdatedAt = DateTimeOffset.Parse("2025-01-03T03:04:05Z")
        };
        configure?.Invoke(project);
        return project;
    }

    private static StudioSessionContext Context() => StudioSessionContext.FromAuthenticatedRequest(Owner, ProjectId);

    private static JsonElement Overview(ProjectDocument project) =>
        JsonSerializer.SerializeToElement(StudioProjectContext.Overview(Context(), project), JsonSerializerOptions.Web);

    [Fact]
    public void OldComicWithOnlyAScript_OpensInEveryStudioReader_WithEmptyDefaults()
    {
        var project = Comic(item => item.ComicScriptJson = OldScript);

        Assert.Equal(ProjectType.Comic, project.Type);
        var script = ProjectService.ReadComicScript(project)!;
        Assert.Equal(1, script.Revision);
        Assert.Equal(ComicReadingDirection.LeftToRight, script.Brief.ReadingDirection);
        Assert.Equal("Le robot partage la clé.", script.Ending);
        Assert.Equal([FirstPanel, SecondPanel], script.Scenes.Single().Panels.Select(panel => panel.Id));
        Assert.All(script.Scenes.Single().Panels, panel => { Assert.Null(panel.Dialogue); Assert.Empty(panel.Characters); });

        var workspace = ComicStoryboardService.Read(project)!;
        Assert.Equal(1, workspace.ScriptRevision);
        Assert.Null(workspace.Draft);
        Assert.Equal(2, workspace.SourcePanels.Count);
        Assert.Equal([FirstPanel, SecondPanel], workspace.RetainedPanelIds);

        Assert.Empty(StudioChangeJournalStore.Read(project).Entries);
        Assert.Equal(0, StudioChangeJournalStore.Read(project).Sequence);
        Assert.Empty(StudioConversationStore.Read(project).Turns);
        Assert.Empty(StudioGenerationService.ReadJournal(project));
        Assert.Equal(0, VisualBibleStorage.Read(project).Revision);
        var preparation = ComicPreparationCheckpoint.Read(project);
        Assert.Null(preparation.Creator);
        Assert.Null(preparation.Review);
        Assert.Null(preparation.Kickoff);
        var continuity = ComicContinuityService.Read(project)!;
        Assert.False(continuity.RequiresReview);
        Assert.Empty(continuity.States);

        var overview = Overview(project);
        Assert.Equal("Comic", overview.GetProperty("projectType").GetString());
        Assert.Equal(1, overview.GetProperty("scriptRevision").GetInt32());
        Assert.Equal(2, overview.GetProperty("scenes")[0].GetProperty("panels").GetArrayLength());
        Assert.Empty(overview.GetProperty("availableLayouts").EnumerateArray());
        Assert.Equal(ProjectId, ProjectService.ToResponse(project).ProjectId);
    }

    [Fact]
    public void ImplicitFreeBoardProject_WithoutScriptOrJournals_OpensAsAnEmptyStudioProject()
    {
        // Free boards created an implicit project with only identity fields and the default type.
        var project = Comic();

        Assert.Null(ProjectService.ReadComicScript(project));
        Assert.Null(ComicStoryboardService.Read(project));
        Assert.Null(ComicContinuityService.Read(project));
        Assert.True(ComicPreparationCheckpoint.IsPristine(project));
        Assert.Empty(StudioChangeJournalStore.Read(project).Entries);
        Assert.Empty(StudioConversationStore.Read(project).Turns);
        Assert.Empty(StudioGenerationService.ReadJournal(project));
        var overview = Overview(project);
        Assert.Equal(JsonValueKind.Null, overview.GetProperty("scriptRevision").ValueKind);
        Assert.Equal(JsonValueKind.Null, overview.GetProperty("scenes").ValueKind);
        Assert.Empty(overview.GetProperty("characters").EnumerateArray());
    }

    [Fact]
    public void PartiallyPreparedComic_KeepsItsStoryboardDraftAndOldCheckpointShape()
    {
        // Pre-kickoff checkpoint (no "kickoff" stage) and a draft with neither approval nor submission fields.
        var project = Comic(item =>
        {
            item.ComicScriptJson = OldScript;
            item.ComicPreparationJson = """{"schemaVersion":1,"creator":null,"review":null}""";
            item.ComicStoryboardJson = $$"""
                {"schemaVersion":1,"revision":2,"scriptRevision":1,"template":1,
                 "placements":[{"sceneId":"{{SceneId}}","panelId":"{{FirstPanel}}","slot":1,"framingNotes":"Plan large","textSafeArea":null}],
                 "omittedPanelIds":["{{SecondPanel}}"]}
                """;
        });

        var workspace = ComicStoryboardService.Read(project)!;
        Assert.Equal(2, workspace.Draft!.Revision);
        Assert.Equal(BoardTemplate.Storyline, workspace.Draft.Template);
        Assert.Null(workspace.Draft.Approval);
        Assert.Null(workspace.Draft.SubmittedApprovalId);
        Assert.Equal("Plan large", Assert.Single(workspace.Draft.Placements).FramingNotes);
        Assert.Equal([SecondPanel], workspace.Draft.OmittedPanelIds);
        Assert.Equal([FirstPanel], workspace.RetainedPanelIds);
        Assert.Null(ComicPreparationCheckpoint.Read(project).Kickoff);
        Assert.False(ComicPreparationCheckpoint.IsPristine(project));
        var partial = Overview(project);
        Assert.Equal(2, partial.GetProperty("scenes")[0].GetProperty("panels").GetArrayLength());
        Assert.Empty(partial.GetProperty("availableLayouts").EnumerateArray());
    }

    [Fact]
    public void OldBookWithDefaultRevision_OpensWithItsChaptersAndNoKickoffState()
    {
        var project = new ProjectDocument
        {
            Id = ProjectId.ToString("D"), OwnerId = Owner, Type = ProjectType.Book, Title = "Mon ancien livre",
            SourceIdea = "Une île mystérieuse",
            Characters = [new() { Id = "hero", Name = "Léa" }],
            BookPlan = new()
            {
                Status = GenerationStatus.Completed,
                Chapters =
                [
                    new() { Id = "c2", Number = 2, Title = "La nuit", Summary = "Orage", ProseStatus = GenerationStatus.Pending },
                    new() { Id = "c1", Number = 1, Title = "L'arrivée", Summary = "Débarquement", CharacterIds = ["hero"],
                        Prose = new string('é', 1300), ProseStatus = GenerationStatus.Completed }
                ]
            }
        };

        var response = BookService.ToResponse(project);
        Assert.Equal(0, response.Revision);
        Assert.False(response.Kickoff);
        Assert.False(response.CanResendKickoff);
        Assert.Null(response.RequestedChapterCount);
        Assert.Equal([1, 2], response.Chapters.Select(chapter => chapter.Number));
        Assert.All(response.Chapters, chapter => Assert.Null(chapter.ImageUri));

        var overview = Overview(project);
        var plan = overview.GetProperty("bookPlan");
        Assert.Equal(0, plan.GetProperty("revision").GetInt32());
        Assert.Equal("c1", plan.GetProperty("chapters")[0].GetProperty("id").GetString());
        Assert.True(plan.GetProperty("chapters")[0].GetProperty("hasProse").GetBoolean());
        Assert.False(plan.GetProperty("chapters")[1].GetProperty("hasProse").GetBoolean());

        var excerpt = Assert.Single(StudioProjectContext.ChapterText(Context(), project, "Corrige le chapitre 1", []));
        Assert.Equal(0, excerpt.Revision);
        Assert.Equal(1200, excerpt.Prose!.Length);
        Assert.Equal(1300, excerpt.ProseLength);
        Assert.True(excerpt.Truncated);
    }

    [Fact]
    public void BookWithoutAPlan_ReadsAsPendingAndEmpty()
    {
        var project = new ProjectDocument
        {
            Id = ProjectId.ToString("D"), OwnerId = Owner, Type = ProjectType.Book, Title = "Livre sans plan", SourceIdea = "Une idée"
        };

        var response = BookService.ToResponse(project);
        Assert.Equal(GenerationStatus.Pending, response.Status);
        Assert.False(response.IsGenerating);
        Assert.Empty(response.Chapters);
        Assert.Empty(StudioProjectContext.ChapterText(Context(), project, "chapitre 1", []));
        Assert.Equal(JsonValueKind.Null, Overview(project).GetProperty("bookPlan").ValueKind);
    }

    [Fact]
    public void UnsupportedSavedState_FailsExplicitlyInsteadOfBeingReset()
    {
        var project = Comic(item =>
        {
            item.ComicScriptJson = OldScript;
            item.StudioChangeJournalJson = """{"schemaVersion":2,"sequence":0,"entries":[]}""";
            item.StudioConversationJson = """{"schemaVersion":9,"turns":[]}""";
            item.StudioGenerationJournalJson = "null";
            item.VisualBibleJson = """{"schemaVersion":7,"revision":1,"entries":[]}""";
            item.ComicPreparationJson = """{"schemaVersion":4,"creator":null,"review":null}""";
        });

        Assert.Throws<InvalidDataException>(() => StudioChangeJournalStore.Read(project));
        Assert.Equal("conversation_invalid", Assert.Throws<StudioConflictException>(() => StudioConversationStore.Read(project)).Message);
        Assert.Throws<InvalidDataException>(() => StudioGenerationService.ReadJournal(project));
        Assert.Throws<InvalidDataException>(() => VisualBibleStorage.Read(project));
        Assert.Throws<InvalidDataException>(() => ComicPreparationCheckpoint.Read(project));
        Assert.Equal(OldScript, project.ComicScriptJson);
        Assert.Equal(1, ProjectService.ReadComicScript(project)!.Revision);
    }

    [Fact]
    public void StudioScope_RefusesAnotherOwnerProjectOrDeletedProject_ForLegacyData()
    {
        var project = Comic(item => item.ComicScriptJson = OldScript);

        Assert.Throws<StudioScopeViolationException>(() => StudioProjectContext.Overview(
            StudioSessionContext.FromAuthenticatedRequest("someone-else", ProjectId), project));
        Assert.Throws<StudioScopeViolationException>(() => StudioProjectContext.Overview(
            StudioSessionContext.FromAuthenticatedRequest(Owner, Guid.NewGuid()), project));
        project.DeletionRequestedAt = DateTimeOffset.UtcNow;
        Assert.Throws<StudioScopeViolationException>(() => StudioProjectContext.Overview(Context(), project));
    }
}
