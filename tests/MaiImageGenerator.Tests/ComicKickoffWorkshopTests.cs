using System.Net;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Components;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace MaiImageGenerator.Tests;

public sealed partial class ComicPreparationWorkshopTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ReadinessHtmlHasAccessibleStatusUploadsAndExplicitDisabledReasons(bool photos, bool generating)
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed" };
        using var http = new HttpClient(api, false) { BaseAddress = new("https://workshop.test") };
        using var applied = await http.PostAsync($"api/projects/{api.ProjectId:D}/comic-preparation/kickoff/{api.StageId:D}/apply", null);
        applied.EnsureSuccessStatusCode();
        await using var services = new ServiceCollection().AddLogging().AddSingleton(new GenerationApiClient(http))
            .AddSingleton<IJSRuntime, NoJsRuntime>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var character = new CharacterDraft { Id = "lea", Name = "Léa" };
        if (photos) character.References.Add(new("photo", "portrait.png"));
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<ComicReadinessCard>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ComicReadinessCard.ProjectId)] = api.ProjectId,
                [nameof(ComicReadinessCard.Generating)] = generating,
                [nameof(ComicReadinessCard.Characters)] = new CharacterDraft[] { character }
            }));
            return WebUtility.HtmlDecode(result.ToHtmlString());
        });
        Assert.Contains("aria-labelledby=\"kickoff-title\"", html);
        Assert.Contains("tabindex=\"-1\"", html);
        Assert.Contains("role=\"status\"", html);
        Assert.Contains("accept=\"image/png,image/jpeg\"", html);
        Assert.Contains("for=\"kickoff-photo-lea\"", html);
        Assert.Contains("for=\"kickoff-name-lea\"", html);
        Assert.Contains("id=\"kickoff-name-lea\"", html);
        Assert.Contains("Enregistrer le nom", html);
        Assert.Contains("4 fichiers par envoi · 10 Mo maximum par image.", html);
        Assert.Contains("Apparaît dans les cases 1, 2, 3, 4, 5, 6", html);
        Assert.Contains(photos ? "1 photo(s)" : "Aucune photo", html);
        Assert.Contains("révision 1", html);
        if (generating) Assert.Contains("Une génération est déjà en cours.", html);
        Assert.DoesNotContain("progressbar", html);
    }

    [Fact]
    public async Task KickoffWizardQueuesWithoutWaitingForAModelAndKeepsTheManualPath()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffSubmissionGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var wizard = await WorkshopRenderer.OpenAsync(api, wizard: true);
        await wizard.EditAsync("", "A lantern guide.");
        await wizard.ClickAsync("Choisir mon univers", startsWith: true);
        await wizard.EditAsync("", "Lantern", "input");
        await wizard.ClickAsync("Voir mon récapitulatif", startsWith: true);
        Assert.Contains("Il ne vous restera qu", await wizard.TextAsync());
        var send = wizard.ClickAsync("Tout préparer avec MAI");
        await wizard.WaitForTextAsync("Préparation du projet");
        Assert.False(await wizard.IsButtonEnabledAsync("Tout préparer avec MAI"));
        Assert.Equal("Queued", api.KickoffState);
        Assert.Null(api.Script);
        api.KickoffSubmissionGate.SetResult();
        await send;
        Assert.EndsWith($"/projects/{api.ProjectId:D}", await wizard.NavigateUriAsync());
        Assert.Equal(["POST /comic-preparation/kickoff"], api.Commands);
    }

    [Theory]
    [InlineData("server")]
    [InlineData("network")]
    [InlineData("timeout")]
    public async Task UnconfirmedKickoffRetainsTheCreatedProjectAndManualPath(string failure)
    {
        using var api = new WorkshopApi
        {
            HasBoards = false,
            KickoffStartError = failure == "server" ? HttpStatusCode.InternalServerError : null,
            KickoffStartException = failure switch
            {
                "network" => new HttpRequestException("Connection lost."),
                "timeout" => new TaskCanceledException("Request timed out."),
                _ => null
            }
        };
        await using var wizard = await WorkshopRenderer.OpenAsync(api, wizard: true);
        await wizard.EditAsync("", "A lantern guide.");
        await wizard.ClickAsync("Choisir mon univers", startsWith: true);
        await wizard.EditAsync("", "Lantern", "input");
        await wizard.ClickAsync("Voir mon récapitulatif", startsWith: true);
        await wizard.ClickAsync("Tout préparer avec MAI");
        Assert.Contains("La préparation n’a pas été confirmée.", await wizard.TextAsync());
        Assert.Contains("ouvrez votre scénario", await wizard.TextAsync());
        Assert.Equal(1, api.ProjectCreates);
        api.KickoffStartError = null;
        api.KickoffStartException = null;
        await wizard.ClickAsync("Tout préparer avec MAI");
        Assert.Equal(1, api.ProjectCreates);
        Assert.EndsWith($"/projects/{api.ProjectId:D}", await wizard.NavigateUriAsync());
    }

    [Theory]
    [InlineData(true, "The project could not be created.")]
    [InlineData(false, "L’idée ou le contexte est trop long pour la préparation. Raccourcissez l’idée ou les notes visuelles avant de réessayer.")]
    public async Task DefinitiveWizardErrorsShowTheCorrectMessage(bool creatingProject, string message)
    {
        using var api = new WorkshopApi
        {
            HasBoards = false,
            CreateProjectError = creatingProject ? HttpStatusCode.InternalServerError : null,
            KickoffStartError = creatingProject ? null : HttpStatusCode.BadRequest
        };
        await using var wizard = await WorkshopRenderer.OpenAsync(api, wizard: true);
        await wizard.EditAsync("", "A lantern guide.");
        await wizard.ClickAsync("Choisir mon univers", startsWith: true);
        await wizard.EditAsync("", "Lantern", "input");
        await wizard.ClickAsync("Voir mon récapitulatif", startsWith: true);
        await wizard.ClickAsync("Tout préparer avec MAI");
        var text = await wizard.TextAsync();
        Assert.Contains(message, text);
        Assert.DoesNotContain("La préparation n’a pas été confirmée.", text);
        Assert.Equal(!creatingProject, text.Contains("ouvrez votre scénario"));
        Assert.Equal(creatingProject ? [] : new[] { "POST /comic-preparation/kickoff" }, api.Commands);
    }

    [Fact]
    public async Task WizardAcceptsTenThousandCharacterFrenchIdeaWithinTheBudget()
    {
        const string sample = "Dans la ville, une aventurière et son ami suivent l’étoile. ";
        var idea = string.Concat(Enumerable.Repeat(sample, 200))[..10_000];
        using var api = new WorkshopApi { HasBoards = false, ExpectedKickoffIdea = idea };
        await using var wizard = await WorkshopRenderer.OpenAsync(api, wizard: true);
        await wizard.EditAsync("", idea);
        var input = Shared.Comics.ComicKickoffInput.Create(
            new(1, idea, Shared.Data.Entities.BoardTemplate.Standard), "Ligne claire.", []);
        Assert.Contains(input.SerializedByteCount().ToString(), await wizard.TextAsync());
        await wizard.ClickAsync("Choisir mon univers", startsWith: true);
        await wizard.EditAsync("", "Lantern", "input");
        await wizard.ClickAsync("Voir mon récapitulatif", startsWith: true);
        await wizard.ClickAsync("Tout préparer avec MAI");
        Assert.Equal(1, api.ProjectCreates);
        Assert.Equal(["POST /comic-preparation/kickoff"], api.Commands);
    }

    [Fact]
    public async Task WizardShowsEncodedBudgetAndBlocksOversizedNonLatinIdeaBeforeProjectCreation()
    {
        using var api = new WorkshopApi { HasBoards = false };
        await using var wizard = await WorkshopRenderer.OpenAsync(api, wizard: true);
        var idea = new string('星', 3000);
        await wizard.EditAsync("", idea);
        var input = Shared.Comics.ComicKickoffInput.Create(
            new(1, idea, Shared.Data.Entities.BoardTemplate.Standard), "Ligne claire.", []);
        Assert.Contains(input.SerializedByteCount().ToString(), await wizard.TextAsync());
        Assert.Contains("32 768 octets maximum", await wizard.TextAsync());
        await wizard.ClickAsync("Choisir mon univers", startsWith: true);
        await wizard.EditAsync("", "Lantern", "input");
        await wizard.ClickAsync("Voir mon récapitulatif", startsWith: true);
        Assert.Contains("octets sur 32 768", await wizard.TextAsync());
        await wizard.ClickAsync("Tout préparer avec MAI");
        Assert.Contains("Raccourcissez l’idée ou les notes visuelles", await wizard.TextAsync());
        Assert.Equal(0, api.ProjectCreates);
        Assert.Empty(api.Commands);
    }

    [Fact]
    public async Task WizardExplainsUnconfirmedProjectCreationTimeoutInFrench()
    {
        using var api = new WorkshopApi { CreateProjectException = new TaskCanceledException("Raw timeout") };
        await using var wizard = await WorkshopRenderer.OpenAsync(api, wizard: true);
        await wizard.EditAsync("", "A lantern guide.");
        await wizard.ClickAsync("Choisir mon univers", startsWith: true);
        await wizard.EditAsync("", "Lantern", "input");
        await wizard.ClickAsync("Voir mon récapitulatif", startsWith: true);
        await wizard.ClickAsync("Tout préparer avec MAI");
        var text = await wizard.TextAsync();
        Assert.Contains("Vérifiez votre liste de projets et raccourcissez votre idée avant de réessayer.", text);
        Assert.DoesNotContain("Raw timeout", text);
        Assert.DoesNotContain("La préparation n’a pas été confirmée.", text);
    }

    [Theory]
    [InlineData("Queued", "Préparation en attente.")]
    [InlineData("Running", "Écriture du scénario")]
    [InlineData("Failed", "La préparation a échoué.")]
    [InlineData("Expired", "Le délai de préparation est dépassé.")]
    [InlineData("Unknown", "peut-être été facturée")]
    [InlineData("Stale", "Votre travail est conservé.")]
    public async Task KickoffRestoresDurableStatesAndOffersExplicitRecovery(string state, string expected)
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = state, KickoffReason = state == "Failed" ? "provider-error" : null };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        Assert.Contains(expected, await workshop.TextAsync());
        Assert.Empty(api.Commands);
        Assert.Null(api.Script);
        if (state is "Queued" or "Running")
        {
            Assert.Contains("Vous pouvez quitter cette page", await workshop.TextAsync());
            Assert.False(await workshop.HasButtonAsync("Réessayer"));
        }
        else
        {
            await workshop.ClickAsync("Réessayer");
            Assert.Equal(["POST /comic-preparation/kickoff"], api.Commands);
            Assert.Contains("Préparation en attente.", await workshop.TextAsync());
        }
    }

    [Fact]
    public async Task KickoffAppliesOnceShowsCastAndRequiresExplicitApprovalWithNamedPhotoConfirmation()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed" };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        var text = string.Join(' ', (await workshop.TextAsync()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("Votre BD est prête à être illustrée", text);
        Assert.Contains("6 cases en 1 scène", text);
        Assert.Contains("Apparaît dans les cases 1, 2, 3, 4, 5, 6", text);
        Assert.Contains("Aucune photo", text);
        Assert.Contains("Importer une photo (PNG ou JPEG)", text);
        Assert.Contains("révision 1", text);
        Assert.Equal([$"POST /comic-preparation/kickoff/{api.StageId:D}/apply"], api.Commands);
        Assert.Null(api.KickoffStoryboard!.Draft!.Approval);
        await workshop.ClickAsync("Illustrer la planche");
        Assert.Contains("Léa n’a pas de photo : son apparence pourra varier", await workshop.TextAsync());
        Assert.Single(api.Commands);
        await workshop.ClickAsync("Illustrer quand même");
        Assert.Equal([$"POST /comic-preparation/kickoff/{api.StageId:D}/apply",
            "POST /comic-storyboard/approval", "POST /guided-boards"], api.Commands);
        Assert.EndsWith($"/projects/{api.ProjectId:D}/boards/{api.BoardId:D}", await workshop.NavigateUriAsync());
        Assert.DoesNotContain("Votre BD est prête à être illustrée", await workshop.TextAsync());
    }

    [Fact]
    public async Task MissingPhotoConfirmationNamesMultipleCharactersAndCanBeDismissed()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed" };
        await using (var first = await WorkshopRenderer.OpenAsync(api))
            Assert.Contains("Votre BD est prête", await first.TextAsync());
        api.ProjectCharacters.Add(new("sam", "Sam", []));
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.ClickAsync("Illustrer la planche");
        Assert.Contains("Léa et Sam n’ont pas de photo : leur apparence pourra varier", await workshop.TextAsync());
        await workshop.ClickAsync("Ajouter les photos d’abord");
        Assert.DoesNotContain("Illustrer quand même", await workshop.TextAsync());
        Assert.True(await workshop.IsButtonEnabledAsync("Illustrer la planche"));
        Assert.Single(api.Commands);
    }

    [Fact]
    public async Task KickoffBlocksUnsavedNamesAndSavedEditorChangesInsteadOfApprovingStaleData()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed" };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.EditAsync("Léa", "Léa pilote", "input");
        Assert.Contains("Enregistrez les noms modifiés", await workshop.TextAsync());
        Assert.False(await workshop.IsButtonEnabledAsync("Illustrer la planche"));
        await workshop.ClickAsync("Enregistrer le nom");
        Assert.True(await workshop.IsButtonEnabledAsync("Illustrer la planche"));
        await workshop.EditAsync("A lantern guide.", "A new scene.");
        Assert.Contains("Enregistrez les modifications", await workshop.TextAsync());
        Assert.False(await workshop.IsButtonEnabledAsync("Illustrer la planche"));
        Assert.DoesNotContain("POST /comic-storyboard/approval", api.Commands);
    }

    [Fact]
    public async Task KickoffApplyConflictPreservesTheProjectAndOffersTheManualPath()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed", ConflictOnApply = true };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        Assert.Contains("Le projet ou les révisions ont changé", await workshop.TextAsync());
        Assert.True(await workshop.HasButtonAsync("Ouvrir mon scénario"));
        Assert.Null(api.Script);
        Assert.Empty(api.ProjectCharacters);
        Assert.Null(api.KickoffStoryboard);
    }

    [Theory]
    [InlineData("content-safety-rejected", "refusée par la sécurité du contenu")]
    [InlineData("invalid-output", "invalide après la réparation autorisée")]
    [InlineData("provider-timeout", "Le délai de préparation est dépassé")]
    public async Task KickoffExplainsPersistedFailureReasons(string reason, string expected)
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Failed", KickoffReason = reason };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        Assert.Contains(expected, await workshop.TextAsync());
        Assert.Empty(api.Commands);
        Assert.Null(api.Script);
    }

    [Fact]
    public async Task KickoffSubmissionRetryReusesTheSavedApproval()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed", FailGuidedSubmission = true };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.ClickAsync("Illustrer la planche");
        await workshop.ClickAsync("Illustrer quand même");
        Assert.Contains("L’envoi de la planche n’a pas été confirmé", await workshop.TextAsync());
        api.FailGuidedSubmission = false;
        await workshop.ClickAsync("Recharger les révisions");
        await workshop.ClickAsync("Illustrer la planche");
        await workshop.ClickAsync("Illustrer quand même");
        Assert.Single(api.Commands, command => command == "POST /comic-storyboard/approval");
        Assert.Equal(2, api.Commands.Count(command => command == "POST /guided-boards"));
    }

    [Fact]
    public async Task KickoffReloadPreservesNameEditsArrivingDuringTheLastRead()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed", FailGuidedSubmission = true };
        await using var workshop = await WorkshopRenderer.OpenAsync(api);
        await workshop.ClickAsync("Illustrer la planche");
        await workshop.ClickAsync("Illustrer quand même");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.BeforeBoardsReturns = async token => { entered.SetResult(); await release.Task.WaitAsync(token); };
        var refresh = workshop.ClickAsync("Recharger les révisions");
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await workshop.EditAsync("Léa", "Léa pilote", "input");
        }
        finally { release.TrySetResult(); }
        await refresh;
        Assert.True(await workshop.HasInputAsync("Léa pilote", "input"));
        Assert.Contains("Enregistrez les noms modifiés", await workshop.TextAsync());
        Assert.False(await workshop.IsButtonEnabledAsync("Illustrer la planche"));
        Assert.Equal("Léa", Assert.Single(api.ProjectCharacters).Name);
    }

    [Fact]
    public async Task AppliedKickoffStatusDoesNotBreakLegacyCreatorReaders()
    {
        using var api = new WorkshopApi { HasBoards = false, KickoffState = "Completed" };
        await using (var first = await WorkshopRenderer.OpenAsync(api))
            Assert.Contains("Votre BD est prête", await first.TextAsync());
        await using var reopened = await WorkshopRenderer.OpenAsync(api);
        Assert.Contains("Votre BD est prête", await reopened.TextAsync());
        Assert.Contains("Version 1 enregistrée", string.Join(' ', (await reopened.TextAsync()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Single(api.Commands);
    }
}
