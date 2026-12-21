using System.Diagnostics;

namespace MaiImageGenerator.Tests;

public sealed class DocumentationValidationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"documentation-validation-{Guid.NewGuid():N}");

    public DocumentationValidationTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "guide.md"),
            "# Guide\n\nLanguage: **English** | [Français](guide.fr.md)\n\n## Limits\n\n[Details](guide.fr.md#limits)\n");
        File.WriteAllText(Path.Combine(_directory, "guide.fr.md"),
            "# Guide\n\nLangue : [English](guide.md) | **Français**\n\n## Limites\n\n[Details](guide.md#limits)\n");
    }

    [Fact]
    public async Task EquivalentSectionsAndReciprocalNavigationPass()
    {
        var result = await Invoke();
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Contains("1 English/French documentation pairs", result.Output);
    }

    [Fact]
    public async Task LocalHtmlResourcesAndLanguageLinksPass()
    {
        File.WriteAllText(Path.Combine(_directory, "asset.svg"), "<svg/>");
        File.WriteAllText(Path.Combine(_directory, "preview.html"),
            """<html lang="en"><a href="preview.fr.html">French</a><img src="asset.svg"></html>""");
        File.WriteAllText(Path.Combine(_directory, "preview.fr.html"),
            """<html lang="fr"><a href="preview.html">English</a><img src="asset.svg"></html>""");
        var result = await Invoke();
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Contains("2 English/French documentation pairs", result.Output);
    }

    [Theory]
    [InlineData("missing-french", "missing language counterpart")]
    [InlineData("orphan-french", "missing language counterpart")]
    [InlineData("navigation", "missing reciprocal language navigation")]
    [InlineData("sections", "language section hierarchy differs")]
    [InlineData("markdown-link", "missing link target")]
    [InlineData("html-link", "missing link target")]
    [InlineData("html-language", "HTML language must be")]
    [InlineData("html-navigation", "missing reciprocal language navigation")]
    public async Task RejectsIncompleteOrBrokenPublishedPages(string fault, string expected)
    {
        var french = Path.Combine(_directory, "guide.fr.md");
        switch (fault)
        {
            case "missing-french":
                File.Delete(french);
                break;
            case "orphan-french":
                File.WriteAllText(Path.Combine(_directory, "orphan.fr.md"), "# Orphan");
                break;
            case "navigation":
                File.WriteAllText(french, "# Guide\n\n## Limites\n");
                break;
            case "sections":
                File.AppendAllText(french, "\n### Extra\n");
                break;
            case "markdown-link":
                File.AppendAllText(french, "\n[Missing](missing.png)\n");
                break;
            default:
                File.WriteAllText(Path.Combine(_directory, "preview.html"),
                    """<html lang="en"><a href="preview.fr.html">French</a></html>""");
                var html = """<html lang="fr"><a href="preview.html">English</a></html>""";
                if (fault == "html-link") html += """<img src="missing.png">""";
                if (fault == "html-language") html = html.Replace("lang=\"fr\"", "lang=\"en\"");
                if (fault == "html-navigation") html = """<html lang="fr"></html>""";
                File.WriteAllText(Path.Combine(_directory, "preview.fr.html"), html);
                break;
        }

        var result = await Invoke();
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expected, result.Error);
    }

    private async Task<(int ExitCode, string Output, string Error)> Invoke()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "scripts", "validate-doc-links.ps1")))
            root = root.Parent;
        Assert.NotNull(root);
        var start = new ProcessStartInfo("pwsh")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var argument in new[]
        {
            "-NoLogo", "-NoProfile", "-File", Path.Combine(root.FullName, "scripts", "validate-doc-links.ps1"),
            "-Paths", Path.Combine(_directory, "guide.md"), "-DocumentationRoot", _directory
        })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        return (process.ExitCode, await output, await error);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
