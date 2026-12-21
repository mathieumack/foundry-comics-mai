using System.Diagnostics;
using System.Text.Json.Nodes;

namespace MaiImageGenerator.Tests;

public sealed class ComicScriptReviewEvaluationTests
{
    [Fact]
    public async Task MissingAnnotations_AreNotAnEmptyReviewedCorpus()
    {
        var outcome = await InvokeScorer();
        Assert.True(outcome.ExitCode == 0, outcome.Error);
        var report = JsonNode.Parse(outcome.Output)!;
        Assert.Equal("unmeasured", report["measurementStatus"]!.GetValue<string>());
        Assert.Null(report["precision"]);
        Assert.Null(report["recall"]);
        Assert.Equal(18, report["totals"]!["eligible"]!.GetValue<int>());
        Assert.Equal(2, report["cases"]!.AsArray().Count(item => item!["outcome"]!.GetValue<string>() == "not-applicable"));
    }

    [Fact]
    public async Task Scorer_ReportsCreativeExceptionsMissedFindingsAndMissingCoverage()
    {
        var evidencePath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(evidencePath, """
                {
                  "schemaVersion": 1, "corpusId": "comic-baseline-v1",
                  "cases": [
                    {
                      "briefId": "E01-13", "scriptVersion": "synthetic", "configurationVersion": "synthetic", "outcome": "reviewed",
                      "humanActionableFindingIds": ["h1"], "reviewerFindingIds": ["r1", "r2", "r3"],
                      "matches": [
                        {"reviewerFindingId": "r1", "humanFindingId": "h1", "falsePositiveCategory": null},
                        {"reviewerFindingId": "r2", "humanFindingId": null, "falsePositiveCategory": "intentional-exception"},
                        {"reviewerFindingId": "r3", "humanFindingId": null, "falsePositiveCategory": "duplicate"}
                      ]
                    },
                    {
                      "briefId": "E01-14", "scriptVersion": "synthetic", "configurationVersion": "synthetic", "outcome": "failed",
                      "humanActionableFindingIds": ["h2"], "reviewerFindingIds": [], "matches": []
                    }
                  ]
                }
                """);

            var outcome = await InvokeScorer("-EvidenceFile", evidencePath);
            Assert.True(outcome.ExitCode == 0, outcome.Error);
            var report = JsonNode.Parse(outcome.Output)!;
            Assert.Equal("partial", report["measurementStatus"]!.GetValue<string>());
            Assert.Equal(1.0 / 3, report["precision"]!.GetValue<double>(), 8);
            Assert.Equal(0.5, report["recall"]!.GetValue<double>());
            Assert.Equal(1, report["falsePositiveCategories"]!["intentional-exception"]!.GetValue<int>());
            Assert.Equal(1, report["falsePositiveCategories"]!["duplicate"]!.GetValue<int>());
            var failed = Assert.Single(report["cases"]!.AsArray(), item => item!["outcome"]!.GetValue<string>() == "failed");
            Assert.Equal("h2", failed!["unmatchedHumanFindingIds"]![0]!.GetValue<string>());

            var evidence = JsonNode.Parse(await File.ReadAllTextAsync(evidencePath))!;
            var duplicate = evidence["cases"]![0]!["matches"]![2]!;
            duplicate["humanFindingId"] = "h1";
            duplicate["falsePositiveCategory"] = null;
            await File.WriteAllTextAsync(evidencePath, evidence.ToJsonString());
            var invalid = await InvokeScorer("-EvidenceFile", evidencePath);
            Assert.NotEqual(0, invalid.ExitCode);
            Assert.Contains("categorize duplicates", invalid.Error);
        }
        finally
        {
            File.Delete(evidencePath);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> InvokeScorer(params string[] arguments)
    {
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-File", FindScorer() }.Concat(arguments))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        return (process.ExitCode, await output, await error);
    }

    private static string FindScorer()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var script = Path.Combine(directory.FullName, "scripts", "comic-script-review-evaluation.ps1");
            if (File.Exists(script))
                return script;
        }
        throw new FileNotFoundException("Cannot find the comic-script review evaluation script.");
    }
}
