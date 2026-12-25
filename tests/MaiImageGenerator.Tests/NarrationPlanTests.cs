using System.Text.Json;
using System.Xml.Linq;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Speech;

namespace MaiImageGenerator.Tests;

public sealed class NarrationPlanTests
{
    private static readonly NarrationLocale French = new("fr-FR");
    private static readonly NarrationVoice Voice = new("fr-FR-Harper", "narrator");
    private const string Model = "MAI-Voice-2.1-Flash";

    [Fact]
    public void Board_ApprovedRevisionUsesOnlyInstantActionAndOrderedLetteringWithStableTies()
    {
        var fixture = new BoardFixture();
        var plan = fixture.Build();
        Assert.Equal(new[] { 2, 1 }, plan.Units.Select(unit => unit.Number));
        Assert.Equal("Case 2 sur 2. Léa ouvre la porte. La lampe oscille. " +
            "Légende : Le soir tombe. Léa dit : « Bonjour ! » « Qui est là ? »", plan.Units[0].Text);
        Assert.Equal("Case 1 sur 2.", plan.Units[1].Text);
        Assert.DoesNotContain("private", string.Join(' ', plan.Units.Select(unit => unit.Text)));
        Assert.Equal(plan.Hash, fixture.Build().Hash);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("missing")]
    [InlineData("unapproved")]
    [InlineData("unsupported")]
    public void Board_FallsBackToAuthorPromptNeverEffectivePrompt(string state)
    {
        var fixture = new BoardFixture();
        switch (state)
        {
            case "changed": fixture.Script = fixture.Script with { Revision = 8 }; break;
            case "missing": fixture.Script = null!; break;
            case "unapproved": fixture.Board.InputSnapshot = null; break;
            case "unsupported": fixture.Script = fixture.Script with { SchemaVersion = 2 }; break;
        }
        Assert.Contains("Author opens a window.", fixture.Build().Units[0].Text);
        Assert.DoesNotContain("Léa ouvre", fixture.Build().Units[0].Text);
        Assert.DoesNotContain("private-effective", fixture.Build().Units[0].Text);
    }

    [Fact]
    public void Board_ScriptDialogueFallbackAndUnknownSpeakerAndEnglishConnectors()
    {
        var fixture = new BoardFixture();
        fixture.Workspace = fixture.Workspace with { Layer = null };
        var french = fixture.Build();
        Assert.Equal("Case 2 sur 2. Léa ouvre la porte. La lampe oscille. Léa dit : « D'abord. » « Ensuite ? »",
            french.Units[0].Text);
        var english = fixture.Build(new("en-US"), new("en-US-Harper", null));
        Assert.Equal("Panel 2 of 2. Léa ouvre la porte. La lampe oscille. Léa says: \"D'abord.\" \"Ensuite ?\"",
            english.Units[0].Text);
        Assert.NotEqual(french.Hash, english.Hash);
        fixture.Workspace = fixture.Workspace with { Panels = fixture.Workspace.Panels.Select(panel => panel with { Speakers = [] }).ToArray() };
        Assert.Contains("« D'abord. »", fixture.Build().Units[0].Text);
        Assert.DoesNotContain("dit :", fixture.Build().Units[0].Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Board_SavedLayerDoesNotRestoreRemovedScriptDialogue(bool keepOtherPanelCaption)
    {
        var fixture = new BoardFixture();
        var layer = fixture.Workspace.Layer!;
        var otherPanelCaption = layer.Blocks.Single(block => block.Kind == LetteringKind.Caption) with
        {
            PanelNumber = 1,
            PanelId = null
        };
        fixture.Workspace = fixture.Workspace with
        {
            Layer = layer with { Blocks = keepOtherPanelCaption ? [otherPanelCaption] : [] }
        };

        var plan = fixture.Build();
        Assert.Equal("Case 2 sur 2. Léa ouvre la porte. La lampe oscille.", plan.Units[0].Text);
        Assert.Equal(keepOtherPanelCaption ? "Case 1 sur 2. Légende : Le soir tombe." : "Case 1 sur 2.", plan.Units[1].Text);

        fixture.Script.Scenes[0].Panels[0].Dialogue![0].Text = "Unspoken script line.";
        Assert.Equal(plan.Hash, fixture.Build().Hash);
    }

    [Theory]
    [InlineData("word")]
    [InlineData("other-panel")]
    [InlineData("voice")]
    [InlineData("style")]
    [InlineData("model")]
    [InlineData("raw-whitespace")]
    [InlineData("revision")]
    public void Board_PlanHashCoversAllSpokenSourcesAndSettings(string change)
    {
        var fixture = new BoardFixture();
        var original = fixture.Build();
        var voice = Voice;
        var model = Model;
        switch (change)
        {
            case "word": fixture.Script.Scenes[0].Panels[0].VisibleAction = "Le vent souffle."; break;
            case "other-panel": fixture.Board.Panels[1].Prompt = "A bird flies."; break;
            case "voice": voice = Voice with { Name = "fr-FR-Grant" }; break;
            case "style": voice = Voice with { Style = null }; break;
            case "model": model = "MAI-Voice-2.1"; break;
            case "raw-whitespace": fixture.Script.Scenes[0].Panels[0].VisibleAction += " "; break;
            case "revision": fixture.Script = fixture.Script with { Revision = 8 }; break;
        }
        var changed = fixture.Build(voice: voice, model: model);
        Assert.NotEqual(original.Hash, changed.Hash);
        if (change == "other-panel") Assert.Equal(original.Units[0].Hash, changed.Units[0].Hash);
    }

    [Fact]
    public void Board_NormalizesNfcWhitespaceControlsAndDoesNotMutateSavedInputs()
    {
        var fixture = new BoardFixture();
        fixture.Script.Scenes[0].Panels[0].DepictedInstant = " Le\u0301a\r\n  ouvre\tla \u0001porte ";
        var before = JsonSerializer.Serialize(new { fixture.Board, fixture.Script, fixture.Workspace });
        Assert.Contains("Léa ouvre la porte.", fixture.Build().Units[0].Text);
        Assert.Equal(before, JsonSerializer.Serialize(new { fixture.Board, fixture.Script, fixture.Workspace }));
        Assert.Equal("An emoji 😀.", NarrationText.Sentence(NarrationText.Normalize("An emoji 😀\ud800\u0000\uffff")));
    }

    [Fact]
    public void Ssml_EscapesInjectedMarkupAndPreservesExactTranscriptWithKindPauses()
    {
        var unit = new NarrationUnit(1, "hash",
        [
            new(NarrationSegmentKind.Heading, "Case 1 sur 1."),
            new(NarrationSegmentKind.Description, "A & B < C > D."),
            new(NarrationSegmentKind.Dialogue, "« </voice><voice name=\"evil\">Bonsoir. »"),
            new(NarrationSegmentKind.Paragraph, "One paragraph.")
        ]);
        var xml = XElement.Parse(NarrationSsml.Build(unit, Voice, Model, "fr-FR"));
        XNamespace synthesis = "http://www.w3.org/2001/10/synthesis", mstts = "http://www.w3.org/2001/mstts";
        Assert.Equal(synthesis + "speak", xml.Name);
        Assert.Equal("fr-FR", xml.Attribute(XNamespace.Xml + "lang")!.Value);
        Assert.Equal("1.0", xml.Attribute("version")!.Value);
        var voice = Assert.Single(xml.Elements(synthesis + "voice"));
        Assert.Equal(Voice.Name + ":" + Model, voice.Attribute("name")!.Value);
        Assert.Equal("narrator", Assert.Single(voice.Elements(mstts + "express-as")).Attribute("style")!.Value);
        Assert.Equal(unit.Text, xml.Value);
        Assert.Equal(new[] { "600ms", "350ms", "350ms", "700ms" },
            xml.Descendants(synthesis + "break").Select(element => element.Attribute("time")!.Value));
        Assert.Single(xml.Descendants(synthesis + "voice"));
        var noStyle = XElement.Parse(NarrationSsml.Build(unit with
        { Segments = [new(NarrationSegmentKind.Description, "Safe\u0000\ud800\u0001")] }, Voice with { Style = null }, Model, "fr-FR"));
        Assert.Empty(noStyle.Descendants(mstts + "express-as"));
        Assert.Equal("Safe", noStyle.Value);
    }

    [Fact]
    public void Book_NormalizesSavedProseAndOmitsAuthorMetadataAndImageDescription()
    {
        var chapter = Chapter("## Le\u0301a  *ouvre* _la_ `porte`.\r\nLa lampe\u0001 oscille.\r\n\r\nUn & <deux>.");
        var before = JsonSerializer.Serialize(chapter);
        var plan = Book(chapter);
        Assert.Equal("Chapitre 2 sur 8. Le phare. Léa ouvre la porte. La lampe oscille. Un & <deux>.", Assert.Single(plan.Units).Text);
        Assert.DoesNotContain("private", plan.Units[0].Text);
        Assert.Equal(before, JsonSerializer.Serialize(chapter));
        var english = Book(chapter, locale: new("en-US"), voice: new("en-US-Harper", "narrator"));
        Assert.StartsWith("Chapter 2 of 8. Le phare.", english.Units[0].Text);
    }

    [Fact]
    public void Book_PacksWholeParagraphsAtExactCapAndUsesConsecutiveUnits()
    {
        var chapter = Chapter("First paragraph.\n\nSecond paragraph.\n\nThird.");
        var cap = "Chapitre 2 sur 8. Le phare. First paragraph.".Length;
        var plan = Book(chapter, cap: cap);
        Assert.Equal(2, plan.Units.Count);
        Assert.Equal("Chapitre 2 sur 8. Le phare. First paragraph.", plan.Units[0].Text);
        Assert.Equal(cap, plan.Units[0].Text.Length);
        Assert.Equal("Second paragraph. Third.", plan.Units[1].Text);
    }

    [Theory]
    [InlineData("First sentence. Second sentence. Third sentence. Fourth sentence.", 32)]
    [InlineData("One two three four five six seven eight nine ten eleven twelve thirteen fourteen", 32)]
    [InlineData("Alpha! Beta? Gamma… Delta. Epsilon. Zeta! Eta? Theta.", 31)]
    public void Book_LongParagraphSplitsAtSentencesThenWhitespaceNeverInsideWords(string prose, int cap)
    {
        var plan = Book(Chapter(prose), cap: cap);
        Assert.All(plan.Units, unit => Assert.InRange(unit.Text.Length, 1, cap));
        Assert.Equal(Enumerable.Range(1, plan.Units.Count), plan.Units.Select(unit => unit.Number));
        var spokenProse = string.Join(' ', plan.Units.SelectMany(unit => unit.Segments)
            .Where(segment => segment.Kind == NarrationSegmentKind.Paragraph).Select(segment => segment.Text));
        Assert.Equal(prose, spokenProse);
        if (prose.StartsWith("First")) Assert.Contains(plan.Units, unit => unit.Text == "First sentence. Second sentence.");
    }

    [Fact]
    public void Book_DefaultCapsAreStrictIncludingHeadingAndRejectSingleOversizedWord()
    {
        var prose = string.Join(' ', Enumerable.Repeat("word", 1800));
        var plan = Book(Chapter(prose));
        Assert.True(plan.Units.Count > 1);
        Assert.All(plan.Units, unit => Assert.True(unit.Text.Length <= 4000));
        Assert.Equal(prose, string.Join(' ', plan.Units.SelectMany(unit => unit.Segments)
            .Where(segment => segment.Kind == NarrationSegmentKind.Paragraph).Select(segment => segment.Text)));
        Assert.Equal("narration_too_long", Assert.Throws<SpeechException>(() => Book(Chapter(new string('w', 4001)))).Code);
        Assert.Equal("narration_too_long", Assert.Throws<SpeechException>(() => Book(Chapter(string.Join(' ', Enumerable.Repeat("word", 6000))))).Code);
        Assert.Equal("narration_too_long", Assert.Throws<SpeechException>(() => Book(Chapter("text"), cap: 20)).Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\r\n \u0001 ** __ `` # \n\n")]
    public void Book_RejectsMissingNormalizedProse(string? prose)
    {
        var error = Assert.Throws<SpeechException>(() => Book(Chapter(prose)));
        Assert.Equal(422, error.Status);
        Assert.Equal("narration_empty", error.Code);
    }

    [Theory]
    [InlineData("word")]
    [InlineData("id")]
    [InlineData("title")]
    [InlineData("voice")]
    [InlineData("style")]
    [InlineData("model")]
    [InlineData("raw-whitespace")]
    public void Book_HashesCoverChapterIdentityAndFullSourceEvenForAnotherClip(string change)
    {
        var chapter = Chapter(string.Join(' ', Enumerable.Repeat("A word.", 1000)));
        var original = Book(chapter);
        var voice = Voice;
        var model = Model;
        switch (change)
        {
            case "word": chapter.Prose = chapter.Prose![..^5] + "other."; break;
            case "id": chapter.Id = "another"; break;
            case "title": chapter.Title = "The hill"; break;
            case "voice": voice = Voice with { Name = "other" }; break;
            case "style": voice = Voice with { Style = null }; break;
            case "model": model = "MAI-Voice-2.1"; break;
            case "raw-whitespace": chapter.Prose += " "; break;
        }
        var changed = Book(chapter, voice: voice, model: model);
        Assert.NotEqual(original.Hash, changed.Hash);
        if (change == "word")
        {
            Assert.Equal(original.Units[0].Hash, changed.Units[0].Hash);
            Assert.NotEqual(original.Units[^1].Hash, changed.Units[^1].Hash);
        }
        if (change == "id") Assert.NotEqual(original.Units[0].Hash, changed.Units[0].Hash);
    }

    [Fact]
    public void Contracts_PreserveDictationDefaultsAndRejectUnmappedClientText()
    {
        var old = JsonSerializer.Deserialize<SpeechCapabilities>("{\"dictation\":{\"enabled\":true,\"maxSeconds\":300}}", JsonSerializerOptions.Web)!;
        Assert.Null(old.Narration);
        Assert.True(old.Dictation.Enabled);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NarrationAudioRequest>(
            "{\"unitNumber\":1,\"locale\":\"fr-FR\",\"planHash\":\"hash\",\"text\":\"client text\"}", JsonSerializerOptions.Web));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NarrationAudioRequest>(
            "{\"unitNumber\":1,\"locale\":\"fr-FR\"}", JsonSerializerOptions.Web));
        var settings = new SpeechOptions();
        Assert.False(settings.Narration.Enabled);
        Assert.False(settings.Dictation.Enabled);
        Assert.Equal(6, settings.Dictation.RequestsPerMinutePerUser);
        Assert.Equal(300, settings.Dictation.MaxAudioSeconds);
        Assert.Equal(4000, settings.Narration.MaxCharacters);
        Assert.Equal(30000, settings.Narration.MaxChapterCharacters);
        Assert.Equal(20, settings.Narration.RequestsPerMinutePerUser);
        Assert.Equal(Model, settings.Narration.Model);
        Assert.True(NarrationConfiguration.IsValid(settings));
    }

    [Theory]
    [InlineData("endpoint")]
    [InlineData("path")]
    [InlineData("query")]
    [InlineData("model")]
    [InlineData("voice")]
    [InlineData("locale")]
    [InlineData("style")]
    [InlineData("format")]
    [InlineData("clip")]
    [InlineData("chapter")]
    [InlineData("limit")]
    public void Configuration_StartupRejectsUnsupportedOrUnsafeSettings(string invalid)
    {
        var narration = new NarrationOptions { Enabled = true };
        var endpoint = "https://sample.cognitiveservices.azure.com/";
        switch (invalid)
        {
            case "endpoint": endpoint = "http://sample.cognitiveservices.azure.com/"; break;
            case "path": endpoint += "other/"; break;
            case "query": endpoint += "?key=secret"; break;
            case "model": narration = new() { Model = "other" }; break;
            case "voice": narration = new() { Voices = new() { ["fr-FR"] = new("en-US-Harper", "narrator") } }; break;
            case "locale": narration = new() { DefaultLocale = "de-DE" }; break;
            case "style": narration = new() { Voices = new() { ["fr-FR"] = new("fr-FR-Harper", "shouting") } }; break;
            case "format": narration = new() { OutputFormat = "audio/wav" }; break;
            case "clip": narration = new() { MaxCharacters = 4001 }; break;
            case "chapter": narration = new() { MaxChapterCharacters = 30001 }; break;
            case "limit": narration = new() { RequestsPerMinutePerUser = 0 }; break;
        }
        Assert.False(NarrationConfiguration.IsValid(new() { Endpoint = endpoint, Narration = narration }));
    }

    private static BookChapter Chapter(string? prose) => new()
    {
        Id = "chapter-two", Number = 2, Title = "Le phare", Prose = prose,
        Summary = "private-summary", Continuity = "private-continuity", CharacterEvents = "private-events",
        ProsePrompt = "private-prose-prompt", ImagePrompt = "private-image-prompt"
    };
    private static NarrationPlan Book(BookChapter chapter, int cap = 4000, NarrationLocale? locale = null,
        NarrationVoice? voice = null, string model = Model) =>
        BookNarrationPlanBuilder.Build(chapter, 8, locale ?? French, voice ?? Voice, model, cap, 30000);

    private sealed class BoardFixture
    {
        private readonly Guid panelId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        public GenerationDocument Board { get; }
        public ComicScriptDraft Script { get; set; }
        public BoardLetteringWorkspace Workspace { get; set; }
        public BoardFixture()
        {
            Board = new()
            {
                Id = "board", Panels = [new() { Number = 2, Prompt = "Author opens a window", EffectivePrompt = "private-effective" },
                    new() { Number = 1, Prompt = "" }],
                InputSnapshot = new() { StoryboardApproval = new() { ScriptRevision = 7, ApprovalId = Guid.NewGuid() } }
            };
            Script = new()
            {
                Revision = 7, Scenes = [new() { Panels = [new()
                {
                    Id = panelId, DepictedInstant = "Léa ouvre la porte", VisibleAction = "La lampe oscille",
                    Framing = "private-framing", Continuity = "private-continuity", ReaderTakeaway = "private-takeaway", ImagePrompt = "private-image",
                    Dialogue = [new() { Order = 2, Text = "Ensuite ?", SpeakerId = "unknown" },
                        new() { Order = 1, Text = "D'abord", SpeakerId = "lea" }]
                }] }]
            };
            var blocks = new[] { Block(3, LetteringKind.Speech, "Qui est là ?", null),
                Block(1, LetteringKind.Caption, "Le soir tombe", null),
                Block(1, LetteringKind.Speech, "Bonjour !", new("lea", 10, 10)) };
            Workspace = new(1, 1, 2, [new(2, panelId, new(0, 0, 1, 1), [new("lea", "Léa")]),
                new(1, null, new(0, 1, 1, 1), [])], new(1, 1, blocks), BoardLetteringImportStatus.Ready, []);
        }
        private BoardLetteringBlock Block(int order, LetteringKind kind, string text, LetteringSpeakerAnchor? anchor) =>
            new(Guid.NewGuid(), 2, panelId, order, kind, text, new(0, 0, 100, 100), LetteringFont.SansSerif, 40, anchor);
        public NarrationPlan Build(NarrationLocale? locale = null, NarrationVoice? voice = null, string model = Model) =>
            NarrationPlanBuilder.Build(Workspace, Board, Script, locale ?? French, voice ?? Voice, model);
    }
}
