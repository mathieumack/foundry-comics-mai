using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;

namespace MaiImageGenerator.Api.Services;

public static class GenerationRequestValidator
{
    public static IReadOnlyDictionary<string, string[]> Validate(CreateGenerationRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        ValidateContext(request.Context, errors);
        ValidatePanels(request.Panels, errors);
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            errors[nameof(request.Title)] = ["A board title is required."];
        }

        if (request.Panels.Count is < 1 or > 8 || request.Panels.Any(panel => string.IsNullOrWhiteSpace(panel.Prompt)))
        {
            errors[nameof(request.Panels)] = ["A generation requires between 1 and 8 panels with non-empty prompts."];
        }
        else if (request.Template is BoardTemplate template &&
                 !TemplateMatchesPanelCount(template, request.Panels.Count))
        {
            errors[nameof(request.Panels)] = ["The panel count must match the selected board template."];
        }

        var characterIds = request.Characters.Select(character => character.Id).ToHashSet(StringComparer.Ordinal);
        if (request.Panels.SelectMany(panel => panel.CharacterIds).Any(characterId => !characterIds.Contains(characterId)))
        {
            errors[nameof(request.Panels)] = ["Panel characters must exist in the request."];
        }

        if (request.Characters.Any(character =>
                string.IsNullOrWhiteSpace(character.Id) ||
                string.IsNullOrWhiteSpace(character.Name) ||
                character.ReferenceIds.Any(referenceId => !Guid.TryParseExact(referenceId, "N", out _))))
        {
            errors[nameof(request.Characters)] = ["Characters must be named and reference server-issued identifiers."];
        }
        if (request.Characters.Select(character => character.Id).Distinct(StringComparer.Ordinal).Count() != request.Characters.Count ||
            request.Characters.Any(character => character.Name?.Length > BoardContextBuilder.MaxIdentityCharacters))
            errors[nameof(request.Characters)] = ["Character identities must be unique and at most 2000 characters."];
        if (request.Panels.Any(panel => request.Characters.Where(character => panel.CharacterIds.Contains(character.Id))
            .SelectMany(character => character.ReferenceIds).Distinct().Count() > BoardContextBuilder.MaxSelectedReferences))
            errors[nameof(request.Panels)] = ["A panel supports at most 16 reference images."];

        return errors;
    }

    public static IReadOnlyDictionary<string, string[]> Validate(
        CreateBoardRequest request,
        IReadOnlyCollection<string> projectCharacterIds,
        bool guided = false)
    {
        var errors = new Dictionary<string, string[]>();
        ValidatePanels(request.Panels, errors);
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            errors[nameof(request.Title)] = ["A board title is required."];
        }

        if (request.Panels.Count is < 1 or > 8 || request.Panels.Any(panel => string.IsNullOrWhiteSpace(panel.Prompt)))
        {
            errors[nameof(request.Panels)] = ["A board requires between 1 and 8 panels with non-empty prompts."];
        }
        else if (!guided && request.Template is BoardTemplate template &&
                 !TemplateMatchesPanelCount(template, request.Panels.Count))
        {
            errors[nameof(request.Panels)] = ["The panel count must match the selected board template."];
        }
        else if (request.Panels.SelectMany(panel => panel.CharacterIds)
                 .Any(characterId => !projectCharacterIds.Contains(characterId)))
        {
            errors[nameof(request.Panels)] = ["Panel characters must exist in the project."];
        }

        return errors;
    }

    private static void ValidatePanels(IReadOnlyList<PanelRequest> panels, Dictionary<string, string[]> errors)
    {
        if (panels.Any(panel => panel.Prompt?.Length > BoardContextBuilder.MaxPromptCharacters ||
            panel.CharacterIds.Count > BoardContextBuilder.MaxSelectedCharacters))
            errors[nameof(CreateBoardRequest.Panels)] = ["Panel prompts support at most 4000 characters and 16 selected characters."];
    }

    private static void ValidateContext(string? context, Dictionary<string, string[]> errors)
    {
        if (context?.Length > BoardContextBuilder.MaxContextCharacters)
            errors[nameof(CreateGenerationRequest.Context)] = ["Board context supports at most 16000 characters."];
    }

    private static bool TemplateMatchesPanelCount(BoardTemplate template, int panelCount) =>
        Enum.IsDefined(template) && BoardTemplateDefinitions.Get(template).Slots.Count == panelCount;
}