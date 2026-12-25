using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Services;

internal static class NarrationPlanBuilder
{
    public static NarrationPlan Build(BoardLetteringWorkspace workspace, GenerationDocument board,
        ComicScriptDraft? script, NarrationLocale locale, NarrationVoice voice, string model)
    {
        var approval = board.InputSnapshot?.StoryboardApproval;
        var scriptIsCurrent = script is not null && approval is not null &&
            script.SchemaVersion == ComicScriptDraft.CurrentSchemaVersion && script.Revision == approval.ScriptRevision;
        var scripted = scriptIsCurrent
            ? script!.Scenes.SelectMany(scene => scene.Panels).ToDictionary(panel => panel.Id)
            : new Dictionary<Guid, ComicScriptPanel>();
        var units = new List<NarrationUnit>();
        var sources = new List<object>();
        foreach (var panel in workspace.Panels)
        {
            var segments = new List<NarrationSegment>
            {
                new(NarrationSegmentKind.Heading, locale.Heading(panel.Number, workspace.Panels.Count))
            };
            var source = panel.PanelId is { } id ? scripted.GetValueOrDefault(id) : null;
            var prompt = board.Panels.Single(item => item.Number == panel.Number).Prompt;
            if (source is not null)
            {
                Add(NarrationSegmentKind.Description, source.DepictedInstant);
                Add(NarrationSegmentKind.Description, source.VisibleAction);
            }
            else Add(NarrationSegmentKind.Description, prompt); // Author input, never EffectivePrompt.

            // LINQ ordering is stable: equal Order values retain their saved list order.
            var blocks = (workspace.Layer?.Blocks ?? []).Where(block => block.PanelNumber == panel.Number)
                .OrderBy(block => block.Order).ToArray();
            var scriptDialogue = workspace.Layer is null ? source?.Dialogue : null;
            if (workspace.Layer is not null)
            {
                foreach (var block in blocks)
                {
                    var text = NarrationText.Normalize(block.Text);
                    if (text.Length == 0) continue;
                    text = NarrationText.Sentence(text);
                    segments.Add(block.Kind == LetteringKind.Caption
                        ? new(NarrationSegmentKind.Caption, locale.Caption(text))
                        : new(NarrationSegmentKind.Dialogue, locale.Says(Speaker(block.Anchor?.SpeakerId), text)));
                }
            }
            else if (scriptDialogue is { } lines)
            {
                foreach (var line in lines.OrderBy(line => line.Order))
                {
                    var text = NarrationText.Normalize(line.Text);
                    if (text.Length > 0)
                        segments.Add(new(NarrationSegmentKind.Dialogue,
                            locale.Says(Speaker(line.SpeakerId), NarrationText.Sentence(text))));
                }
            }
            units.Add(new(panel.Number, NarrationHash.Unit(locale, voice, model, board.Id, panel.Number, segments), segments));
            sources.Add(new
            {
                panel.Number, panel.PanelId, panel.Speakers,
                Prompt = source is null ? prompt : null,
                source?.DepictedInstant, source?.VisibleAction,
                Dialogue = scriptDialogue, Blocks = blocks
            });
            continue;

            void Add(NarrationSegmentKind kind, string? value)
            {
                var text = NarrationText.Normalize(value);
                if (text.Length > 0) segments.Add(new(kind, NarrationText.Sentence(text)));
            }
            string? Speaker(string? speakerId)
            {
                var name = NarrationText.Normalize(panel.Speakers.FirstOrDefault(item => item.Id == speakerId)?.Name);
                return name.Length == 0 ? null : name;
            }
        }
        return new(locale.Code, NarrationHash.Of("board/1", board.Id, locale.Code, voice.Name, voice.Style, model,
            approval?.ApprovalId, approval?.ScriptRevision, script?.Revision, workspace.Layer?.Revision,
            sources, units.Select(unit => unit.Hash).ToArray()), units);
    }
}
