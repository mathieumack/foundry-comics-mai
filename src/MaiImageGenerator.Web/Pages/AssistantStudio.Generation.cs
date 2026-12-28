using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace MaiImageGenerator.Web.Pages;

public partial class AssistantStudio
{
    private IReadOnlyList<StudioGenerationStatus> generationProposals = [];
    private string? generationError;
    private bool generationLoading;
    private Guid? focusGeneration;
    private readonly HashSet<Guid> confirmedHere = [];
    private readonly HashSet<Guid> advancedHere = [];
    private readonly HashSet<string> announcedImages = [];
    private readonly Dictionary<(Guid Board, int Panel), SelectionCommand> selectionCommands = [];
    private readonly Dictionary<(Guid Board, int Panel), Guid> previousSelections = [];
    private readonly Dictionary<(Guid Board, int Panel), string> reformulationDrafts = [];
    private (Guid ProposalId, Guid GenerationId)? boardToFollow;
    private Guid? confirmedBoardToTrack;
    private CancellationTokenSource? generationCancellation;
    private Task? generationTask;

    private sealed record SelectionCommand(SelectPanelVersionRequest Request, bool Uncertain);

    private async Task ReloadGenerationProposalsAsync(Guid id)
    {
        var version = loadVersion;
        if (disposed || ProjectId != id) return;
        generationLoading = true;
        generationError = null;
        try
        {
            var loaded = await Studio.GenerationsAsync(id, lifetime.Token);
            if (disposed || ProjectId != id || version != loadVersion) return;
            generationProposals = loaded.OrderByDescending(item => item.Proposal.CreatedAt).ToArray();
            FollowCorrelatedBoard();
            StartGenerationProgress(id);
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            if (!disposed && ProjectId == id && version == loadVersion)
                generationError = "Le journal de génération n'a pas pu être vérifié. Les états affichés peuvent être anciens. " + exception.Message;
        }
        finally { if (version == loadVersion) generationLoading = false; }
    }

    private Task ProposeBoardAsync() => ProposeGenerationAsync(new("board", [], "Nouvelle planche demandée par l'auteur."));

    private async Task ProposePanelAsync(StudioPanelIntent intent)
    {
        if (board?.Run?.StoryboardApproval is not { } approval || script is null) return;
        var placements = approval.Placements.OrderBy(item => item.Slot).ToArray();
        if (intent.PanelNumber < 1 || intent.PanelNumber > placements.Length) return;
        var panelId = placements[intent.PanelNumber - 1].PanelId;
        if (!script.Scenes.SelectMany(scene => scene.Panels).Any(panel => panel.Id == panelId)) return;
        await ProposeGenerationAsync(new("panels", [panelId],
            intent.Retry ? "Nouvelle tentative demandée par l'auteur." : "Reformulation demandée par l'auteur.",
            board.GenerationId, intent.Retry, intent.Prompt, intent.SourceVersionId));
    }

    private async Task ProposeGenerationAsync(StudioGenerationRequest request)
    {
        if (project is null || busy || generationLoading || generationError is not null) return;
        var id = project.ProjectId;
        var version = loadVersion;
        busy = true;
        error = null;
        try
        {
            var proposal = await Studio.ProposeGenerationAsync(id, request, lifetime.Token);
            if (disposed || ProjectId != id || version != loadVersion) return;
            focusGeneration = proposal.Id;
            mobileExpanded = true;
            announcement = $"Proposition payante de {proposal.Images} image(s). Confirmez pour approuver et lancer ; rien n'a démarré.";
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        { if (!disposed && version == loadVersion) error = "Proposition non confirmée. Vérifiez le journal avant une nouvelle demande. " + exception.Message; }
        finally
        {
            if (!disposed && ProjectId == id && version == loadVersion)
            {
                await ReloadGenerationProposalsAsync(id);
                busy = false;
            }
        }
    }

    private async Task SaveVisualSelectionAsync(StudioGenerationStatus status, StudioVisualSelectionRequest request)
    {
        if (project is null || busy || generationLoading || generationError is not null ||
            generationProposals.SingleOrDefault(item => item.Proposal.Id == status.Proposal.Id) is not
                { Status: "Proposed", Proposal.ConfirmedAt: null, Proposal.Scope: "board" }) return;
        var id = project.ProjectId;
        var version = loadVersion;
        busy = true;
        error = null;
        try
        {
            // Saving a choice is reversible and generates nothing; consent is still a separate author click.
            await Studio.SelectVisualEntriesAsync(id, status.Proposal.Id, request, lifetime.Token);
            if (disposed || version != loadVersion || ProjectId != id) return;
            focusGeneration = status.Proposal.Id;
            announcement = "Choix des entrées visuelles enregistré. Rien n'a démarré ; confirmez pour lancer la planche.";
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        { if (!disposed && version == loadVersion) error = "Choix non enregistré. Aucune opération n'a démarré. " + exception.Message; }
        finally
        {
            if (!disposed && version == loadVersion && ProjectId == id)
            {
                await ReloadGenerationProposalsAsync(id);
                busy = false;
            }
        }
    }

    private bool GenerationVerifyOnly(StudioGenerationStatus item) =>
        item.Status == "DispatchUnconfirmed" ||
        item.Status == "Proposed" && confirmedHere.Contains(item.Proposal.Id) ||
        item.Status == "AwaitingNextPanel" && item.Proposal.Commands.FirstOrDefault(command => command.ReservedAt is null) is { } next &&
            advancedHere.Contains(next.Id);

    private async Task GenerationCommandAsync(Guid proposalId, bool advance)
    {
        if (project is null || busy || generationLoading || generationError is not null) return;
        var item = generationProposals.SingleOrDefault(item => item.Proposal.Id == proposalId);
        if (item is null || GenerationVerifyOnly(item)) return;
        if (advance)
        {
            if (item.Status != "AwaitingNextPanel" || item.Proposal.ConfirmedAt is null ||
                item.Proposal.Commands.FirstOrDefault(command => command.ReservedAt is null) is not { } next ||
                !advancedHere.Add(next.Id)) return;
        }
        else if (item.Status != "Proposed" || item.Proposal.ConfirmedAt is not null || !confirmedHere.Add(proposalId)) return;
        if (!advance && item.Proposal.Scope == "board")
            boardToFollow = (proposalId, item.Proposal.GenerationId);
        var id = project.ProjectId;
        var version = loadVersion;
        busy = true;
        error = null;
        try
        {
            var observed = await Studio.GenerationCommandAsync(id, proposalId, advance, lifetime.Token);
            if (disposed || version != loadVersion || ProjectId != id) return;
            FollowCorrelatedBoard(observed);
            focusGeneration = proposalId;
            announcement = advance ? "Suite du lot consenti demandée." : "Confirmation enregistrée. Suivez les images et choisissez vos versions.";
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        { if (!disposed && version == loadVersion) error = "État incertain : vérification uniquement, sans renvoi automatique. " + exception.Message; }
        finally
        {
            if (!disposed && version == loadVersion && ProjectId == id)
            {
                await ReloadGenerationProposalsAsync(id);
                await ReloadGenerationArtworkAsync(id);
                busy = false;
            }
        }
    }

    private void FollowCorrelatedBoard(StudioGenerationStatus? observed = null)
    {
        if (boardToFollow is not { } expected) return;
        observed ??= generationProposals.SingleOrDefault(item => item.Proposal.Id == expected.ProposalId);
        if (observed?.Proposal is not { Scope: "board", State: "Confirmed", ConfirmedAt: not null } proposal ||
            proposal.ProjectId != ProjectId || proposal.Id != expected.ProposalId || proposal.GenerationId != expected.GenerationId ||
            observed.Status == "DispatchUnconfirmed" || observed.Generation is not { } correlated ||
            correlated.GenerationId != expected.GenerationId) return;
        // This author confirmation, not list ordering, chooses the board to display.
        boardToFollow = null;
        confirmedBoardToTrack = correlated.GenerationId;
        ResetSelectedBoard(correlated.GenerationId);
        board = correlated;
        IncludeTrackedBoard();
        StartArtworkRefresh(proposal.ProjectId, correlated.GenerationId);
    }

    private void IncludeTrackedBoard()
    {
        if (board is not { } current || current.GenerationId != confirmedBoardToTrack ||
            selectedBoard != current.GenerationId || boards.Any(item => item.GenerationId == current.GenerationId)) return;
        // A correlated response can precede the board-list read. Keep its exact ID available.
        boards = boards.Append(new(current.GenerationId, current.Title, current.CreatedAt, current.Status,
            current.BoardUri, current.PanelCount, current.CompletedPanelCount)).ToArray();
    }

    private string ReformulationDraft(Guid boardId, int panel) =>
        reformulationDrafts.GetValueOrDefault((boardId, panel), "");

    private void SetReformulationDraft(Guid boardId, int panel, string value)
    {
        if (disposed || board?.GenerationId != boardId) return;
        if (string.IsNullOrEmpty(value)) reformulationDrafts.Remove((boardId, panel));
        else reformulationDrafts[(boardId, panel)] = value;
    }

    private async Task ReloadGenerationArtworkAsync(Guid id)
    {
        try { await ReloadProjectAsync(id); }
        catch (AccessTokenNotAvailableException exception) { if (ProjectId == id) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        { if (!disposed && ProjectId == id) artworkError = "Les images n'ont pas pu être actualisées. " + exception.Message; }
    }

    private async Task VerifyGenerationAsync()
    {
        if (project is null || busy || generationLoading) return;
        var id = project.ProjectId;
        await ReloadGenerationProposalsAsync(id);
        if (!disposed && ProjectId == id) await ReloadGenerationArtworkAsync(id);
    }

    private void StartGenerationProgress(Guid id)
    {
        if (generationCancellation is not null || !generationProposals.Any(item => item.Status is "Queued" or "Running")) return;
        generationCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        generationTask = PollGenerationAsync(id, generationCancellation);
    }

    private async Task PollGenerationAsync(Guid id, CancellationTokenSource cancellation)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            while (await timer.WaitForNextTickAsync(cancellation.Token))
            {
                await InvokeAsync(async () =>
                {
                    if (disposed || ProjectId != id || generationCancellation != cancellation || busy) return;
                    // GET is observational. Continuing a consented batch is an explicit author button.
                    await ReloadGenerationProposalsAsync(id);
                    if (disposed || ProjectId != id || cancellation.IsCancellationRequested) return;
                    await ReloadGenerationArtworkAsync(id);
                    StateHasChanged();
                    if (generationError is not null || !generationProposals.Any(item => item.Status is "Queued" or "Running"))
                        cancellation.Cancel();
                });
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (generationCancellation == cancellation) generationCancellation = null;
            cancellation.Dispose();
        }
    }

    private bool SelectionUncertain(int panel) => board is { } current &&
        selectionCommands.TryGetValue((current.GenerationId, panel), out var command) && command.Uncertain;

    private Guid? PreviousSelection(int panel) => board is { } current &&
        previousSelections.TryGetValue((current.GenerationId, panel), out var selected) ? selected : null;

    private async Task SelectVersionAsync(int panelNumber, Guid versionId)
    {
        if (project is null || board is not { CanEditPanels: true } current || busy || SelectionUncertain(panelNumber) ||
            current.Status is GenerationStatus.Pending or GenerationStatus.Processing or GenerationStatus.Canceled) return;
        var panel = current.Panels.SingleOrDefault(panel => panel.Number == panelNumber);
        if (panel is null || SelectionMatches(current, panelNumber, versionId)) return;
        if (panel.Versions?.Any(version => Guid.TryParse(version.Id, out var id) && id == versionId &&
            version.Status == PanelGenerationStatus.Completed) != true) return;
        var key = (current.GenerationId, panelNumber);
        var command = new SelectPanelVersionRequest(Guid.NewGuid(), versionId, current.Revision);
        selectionCommands[key] = new(command, true); // Preserve this ID even if the response is lost. Never auto-resend.
        previousSelections[key] = Guid.TryParse(panel.SelectedVersionId, out var previous) ? previous : Guid.Empty;
        var version = loadVersion;
        busy = true;
        error = null;
        try
        {
            var updated = await Generation.SelectPanelVersionAsync(current.GenerationId, panelNumber, command, lifetime.Token);
            if (disposed || version != loadVersion || selectedBoard != current.GenerationId) return;
            board = updated;
            if (SelectionMatches(updated, panelNumber, versionId))
            {
                selectionCommands[key] = new(command, false);
                announcement = $"Sélection de la case {panelNumber} sauvegardée. Aucune nouvelle image générée.";
            }
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        { if (!disposed && version == loadVersion) error = "Sélection non confirmée. Vérification par lecture uniquement ; aucun renvoi ni nouvel identifiant. " + exception.Message; }
        finally
        {
            if (!disposed && version == loadVersion && selectedBoard == current.GenerationId)
            {
                await VerifySelectionCoreAsync(current.GenerationId);
                busy = false;
            }
        }
    }

    private static bool SelectionMatches(GenerationResponse current, int panel, Guid versionId) =>
        current.Panels.SingleOrDefault(item => item.Number == panel) is { } selected &&
        (Guid.TryParse(selected.SelectedVersionId, out var id) ? id == versionId : versionId == Guid.Empty);

    private async Task VerifySelectionAsync()
    {
        if (board is null || busy) return;
        await VerifySelectionCoreAsync(board.GenerationId);
    }

    private async Task VerifySelectionCoreAsync(Guid boardId)
    {
        var version = loadVersion;
        try
        {
            var loaded = await Generation.GetAsync(boardId, lifetime.Token);
            if (disposed || version != loadVersion || selectedBoard != boardId) return;
            board = loaded;
            foreach (var pair in selectionCommands.Where(pair => pair.Key.Board == boardId && pair.Value.Uncertain).ToArray())
                if (SelectionMatches(loaded, pair.Key.Panel, pair.Value.Request.VersionId))
                {
                    selectionCommands[pair.Key] = pair.Value with { Uncertain = false };
                    announcement = $"Sélection de la case {pair.Key.Panel} vérifiée dans l'état sauvegardé.";
                }
            StartArtworkRefresh(project!.ProjectId, boardId);
        }
        catch (AccessTokenNotAvailableException exception) { if (version == loadVersion) exception.Redirect(); }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        { if (!disposed && version == loadVersion) artworkError = "La sélection sauvegardée n'a pas pu être vérifiée. " + exception.Message; }
    }

    private Task ImageAvailableAsync(string uri)
    {
        if (!disposed && announcedImages.Add(uri))
            announcement = $"Nouvelle illustration disponible ({announcedImages.Count}). Votre sélection reste la vôtre.";
        return Task.CompletedTask;
    }

    private string GenerationJobLabel(JsonElement data)
    {
        var id = data.TryGetProperty("generationProposalId", out var jobId) ? jobId :
            data.TryGetProperty("proposalId", out var proposalId) ? proposalId : default;
        var current = id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var key)
            ? generationProposals.SingleOrDefault(item => item.Proposal.Id == key) : null;
        if (current is not null)
            return $"{current.Status} · {current.Proposal.Images} image(s) demandée(s).";
        return data.TryGetProperty("status", out var state)
            ? $"Dernier état sauvegardé : {state.GetString()}. Actualisez pour vérifier."
            : "Proposition d'images enregistrée. Vérifiez le journal avant de confirmer ; aucun lancement automatique.";
    }

    private async Task ApplyAndRegenerateAsync(Guid changeId)
    {
        if (project is null || busy) return;
        var id = project.ProjectId;
        var version = loadVersion;
        await ChangeAsync(changeId, StudioChangeAction.Apply);
        if (disposed || version != loadVersion || ProjectId != id || journalError is not null || error is not null ||
            changes.SingleOrDefault(change => change.Id == changeId) is not { State: StudioChangeState.Applied } applied) return;
        // Only a known panel edit with a complete, unambiguous mapping can use the existing board.
        var numbers = applied.Impact?.OutdatedPanels ?? [];
        var approval = board?.Run?.StoryboardApproval;
        var placements = approval?.Placements.OrderBy(item => item.Slot).ToArray() ?? [];
        var ids = numbers.Where(number => number >= 1 && number <= placements.Length)
            .Select(number => placements[number - 1].PanelId).Distinct().ToArray();
        var safePanels = applied.Kind.StartsWith("script.panel.", StringComparison.Ordinal) &&
            applied.Target.Type == "panel" && Guid.TryParse(applied.Target.Id, out var target) &&
            numbers.Length is > 0 and <= 8 && ids.Length == numbers.Length && ids.Contains(target) &&
            numbers.All(number => storyboard?.Draft?.Placements.SingleOrDefault(placement => placement.Slot == number)?.PanelId ==
                placements[number - 1].PanelId) &&
            ids.All(panelId => script?.Scenes.SelectMany(scene => scene.Panels).Any(panel => panel.Id == panelId) == true);
        await ProposeGenerationAsync(safePanels
            ? new("panels", ids, "Retouche appliquée ; proposition de nouvelles images à confirmer.", board!.GenerationId)
            : new("board", [], "Retouche appliquée ; nouvelle planche entière à confirmer pour intégrer les changements."));
    }
}
