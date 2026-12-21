using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Services;

namespace MaiImageGenerator.Tests;

public sealed class CreativeHarnessValidationTests
{
    [Theory]
    [InlineData("context")]
    [InlineData("prompt")]
    [InlineData("identity")]
    [InlineData("references")]
    public void ApiContextBounds_AcceptExactLimit_RejectOneMore(string field)
    {
        var references = Enumerable.Range(0, BoardContextBuilder.MaxSelectedReferences)
            .Select(_ => Guid.NewGuid().ToString("N")).ToArray();
        var request = new CreateGenerationRequest(
            "Title", null, new string('c', BoardContextBuilder.MaxContextCharacters), false, null,
            [new(new string('p', BoardContextBuilder.MaxPromptCharacters), ["hero"])],
            [new("hero", new string('i', BoardContextBuilder.MaxIdentityCharacters), references)]);
        Assert.Empty(GenerationRequestValidator.Validate(request));
        request = field switch
        {
            "context" => request with { Context = request.Context + "c" },
            "prompt" => request with { Panels = [new(request.Panels[0].Prompt + "p", ["hero"])] },
            "identity" => request with { Characters = [new("hero", request.Characters[0].Name + "i", references)] },
            _ => request with { Characters = [new("hero", request.Characters[0].Name, [.. references, Guid.NewGuid().ToString("N")])] }
        };
        Assert.NotEmpty(GenerationRequestValidator.Validate(request));
    }

    [Fact]
    public void ProjectBoardBoundary_AlsoRejectsOversizedScenePrompt()
    {
        var request = new CreateBoardRequest("Title", null, false, null,
            [new(new string('p', BoardContextBuilder.MaxPromptCharacters + 1), [])]);
        Assert.NotEmpty(GenerationRequestValidator.Validate(request, []));
    }
}
