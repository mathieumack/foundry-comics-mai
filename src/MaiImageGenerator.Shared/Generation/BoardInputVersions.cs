using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Generation;

public static class BoardInputVersions
{
    public const string PromptTemplate = "board-prompts/1";
    public const string VisualBiblePromptTemplate = "board-prompts/2";
    public const string ContinuityPromptTemplate = "board-prompts/3";
    public const string Layout = "board-layouts/1";
    public const string GuidedLayout = "comic-storyboard-layouts/1";
    public const string RewriteInstructions = """
        You are an art director specializing in image-generation prompts. Rewrite the supplied context and panel
        description into one autonomous prompt. Preserve the requested characters, action, framing, visual style,
        displayed text, dialogue, and constraints. Return only the final prompt without Markdown or commentary.
        """;

    public static bool HasSupportedPrompt(GenerationInputSnapshot snapshot) => snapshot.Version switch
    {
        1 or 2 => snapshot.PromptTemplateVersion == PromptTemplate,
        3 => snapshot.PromptTemplateVersion == VisualBiblePromptTemplate,
        4 => snapshot.PromptTemplateVersion == ContinuityPromptTemplate,
        _ => false
    };

    public static BoardTemplateDefinition ResolveLayout(GenerationInputSnapshot snapshot, int panelCount) =>
        (snapshot.Version, snapshot.LayoutVersion, snapshot.StoryboardApproval) switch
        {
            (1, Layout, null) => BoardTemplateDefinitions.Resolve(snapshot.Template, panelCount),
            (2 or 3 or 4, GuidedLayout, { } approval) when approval.Template == snapshot.Template => approval.GetLayout(panelCount),
            _ => throw new InvalidDataException("The generation input snapshot layout is unsupported or invalid.")
        };
}
