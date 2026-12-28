using System.Net;
using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.JSInterop;
using static MaiImageGenerator.Web.Models.BoardLetteringLayer;

namespace MaiImageGenerator.Web.Components;

public partial class BoardLetteringEditor
{
    [Parameter] public Guid ProjectId { get; set; }
    [Parameter] public Guid BoardId { get; set; }
    [Parameter] public int? InitialPanelNumber { get; set; }
    [Parameter] public bool LoadOnOpen { get; set; }
    [Parameter] public bool IsArtworkBusy { get; set; }
    [Parameter] public Func<int, string?>? PanelImage { get; set; }
    [Parameter] public Func<int, string?>? PanelDescriptionId { get; set; }
    [Parameter] public EventCallback<bool> DirtyChanged { get; set; }
    [Parameter] public EventCallback<int> RevisionObserved { get; set; }

    private readonly CancellationTokenSource lifetime = new();
    private BoardLetteringWorkspace? workspace;
    private List<BoardLetteringBlock>? blocks;
    private Guid? blockId;
    private int panelNumber, revision;
    private bool busy, loading, dirty, needsReload;
    private string? error;

    private BoardLetteringBlock? ActiveBlock => blocks?.Find(item => item.Id == blockId);
    private BoardLetteringPanel? ActivePanel => workspace?.Panels.FirstOrDefault(item => item.Number == panelNumber);
    private bool CannotAdd => busy || blocks is not { Count: < MaxBlocks } ||
        blocks.Count(item => item.PanelNumber == panelNumber) >= MaxBlocksPerPanel;
    private bool CanSave => dirty && !busy && !needsReload && !IsArtworkBusy && ValidationMessage is null;
    private string? ValidationMessage
    {
        get
        {
            if (blocks is null)
                return null;
            if (blocks.Sum(item => item.Text.Length) > MaxTotalTextLength)
                return $"Limitez le texte de la planche à {MaxTotalTextLength} caractères.";
            foreach (var block in blocks)
            {
                if (string.IsNullOrWhiteSpace(block.Text))
                    return $"Saisissez le texte du bloc {block.Order}.";
                if (!block.Box.FitsPanel() || block.FontSize is < MinFontSize or > MaxFontSize ||
                    block.Anchor is { } anchor && (anchor.X is < 0 or > PanelUnits || anchor.Y is < 0 or > PanelUnits))
                    return $"Corrigez la géométrie ou la taille de police du bloc {block.Order}.";
            }
            return null;
        }
    }

    protected override async Task OnInitializedAsync()
    {
        if (InitialPanelNumber is { } initial)
            panelNumber = initial;
        if (LoadOnOpen)
            await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (busy)
            return;
        var token = lifetime.Token;
        if (dirty && !await JS.InvokeAsync<bool>("confirm", token, "Abandonner les modifications locales et recharger le calque enregistré ?"))
            return;
        busy = loading = true;
        error = null;
        try
        {
            var data = await Client.ReadBoardLetteringAsync(ProjectId, BoardId, token);
            token.ThrowIfCancellationRequested();
            if (data.SchemaVersion != CurrentSchemaVersion || data.Panels.Count == 0 ||
                data.Layer is { SchemaVersion: not CurrentSchemaVersion })
                throw new GenerationApiException("Unsupported lettering workspace.");

            workspace = data;
            blocks = data.Layer?.Blocks.ToList();
            revision = data.Layer?.Revision ?? 0;
            needsReload = false;
            SelectPanel(data.Panels.Any(panel => panel.Number == panelNumber) ? panelNumber : data.Panels[0].Number);
            await SetDirtyAsync(false);
            await RevisionObserved.InvokeAsync(revision);
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            error = "Impossible de charger le lettrage de cette planche. Réessayez.";
        }
        finally { busy = loading = false; }
    }

    private async Task SaveAsync()
    {
        if (!CanSave || blocks is null)
            return;
        var token = lifetime.Token;
        busy = true;
        error = null;
        try
        {
            var saved = await Client.SaveBoardLetteringAsync(ProjectId, BoardId,
                new(CurrentSchemaVersion, revision, blocks.ToArray()), token);
            token.ThrowIfCancellationRequested();
            revision = saved.Revision;
            blocks = saved.Blocks.ToList();
            await SetDirtyAsync(false);
            await RevisionObserved.InvokeAsync(revision);
        }
        catch (AccessTokenNotAvailableException exception) { exception.Redirect(); }
        catch (GenerationApiException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            needsReload = true;
            error = "Conflit d’enregistrement. Vos modifications locales sont conservées. Copiez le texte à garder avant de recharger le calque enregistré.";
        }
        catch (GenerationApiException exception) when (exception.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
        {
            error = "Le lettrage a été refusé. Vérifiez le texte, la taille et la position des blocs avant de réessayer.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is GenerationApiException or HttpRequestException or JsonException or OperationCanceledException)
        {
            error = "L’enregistrement n’a pas pu être confirmé. Vos modifications locales sont conservées.";
        }
        finally { busy = false; }
    }

    private Task StartAsync(bool import)
    {
        if (busy || blocks is not null || workspace is null ||
            import && workspace.ImportStatus != BoardLetteringImportStatus.Ready)
            return Task.CompletedTask;

        blocks = import ? workspace.ImportBlocks.ToList() : [];
        if (blocks.FirstOrDefault() is { } first)
            SelectBlock(first);
        return SetDirtyAsync(true);
    }

    private void SelectPanel(int number)
    {
        panelNumber = number;
        blockId = blocks?.Find(item => item.PanelNumber == number)?.Id;
    }

    private void SelectBlock(BoardLetteringBlock block)
    {
        panelNumber = block.PanelNumber;
        blockId = block.Id;
    }

    private Task AddAsync(LetteringKind kind)
    {
        if (CannotAdd || blocks is null || ActivePanel is not { } target)
            return Task.CompletedTask;

        var block = new BoardLetteringBlock(Guid.NewGuid(), target.Number, target.PanelId, blocks.Count + 1,
            kind, string.Empty, new(80, 80, 650, 200), LetteringFont.SansSerif, 40, null);
        blocks.Add(block);
        SelectBlock(block);
        return SetDirtyAsync(true);
    }

    private Task UpdateAsync(BoardLetteringBlock block)
    {
        if (busy || blocks is null)
            return Task.CompletedTask;
        var index = blocks.FindIndex(item => item.Id == block.Id);
        if (index < 0 || blocks[index] == block)
            return Task.CompletedTask;
        blocks[index] = block;
        return SetDirtyAsync(true);
    }

    private Task SetSpeakerAsync(BoardLetteringBlock block, string speakerId) =>
        UpdateAsync(block with
        {
            Anchor = string.IsNullOrEmpty(speakerId) ? null : block.Anchor is { } anchor
                ? anchor with { SpeakerId = speakerId }
                : new(speakerId, block.Box.X + block.Box.Width / 2, block.Box.Y + block.Box.Height)
        });

    private Task MoveAsync(BoardLetteringBlock block, int offset)
    {
        if (busy || blocks is null)
            return Task.CompletedTask;
        var from = blocks.FindIndex(item => item.Id == block.Id);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= blocks.Count)
            return Task.CompletedTask;
        (blocks[from], blocks[to]) = (blocks[to] with { Order = from + 1 }, blocks[from] with { Order = to + 1 });
        return SetDirtyAsync(true);
    }

    private Task RemoveAsync(BoardLetteringBlock block)
    {
        if (busy || blocks is null || blocks.RemoveAll(item => item.Id == block.Id) == 0)
            return Task.CompletedTask;
        for (var index = block.Order - 1; index < blocks.Count; index++)
            blocks[index] = blocks[index] with { Order = index + 1 };
        SelectPanel(block.PanelNumber);
        return SetDirtyAsync(true);
    }

    private async Task SetDirtyAsync(bool value)
    {
        if (dirty == value)
            return;
        dirty = value;
        await DirtyChanged.InvokeAsync(value);
    }

    private static string ImportMessage(BoardLetteringImportStatus status) => status switch
    {
        BoardLetteringImportStatus.Unavailable => "Cette planche ne contient pas de dialogues approuvés conservés. Saisissez votre texte manuellement.",
        BoardLetteringImportStatus.Empty => "Aucun dialogue explicite n’a été conservé pour ces cases.",
        BoardLetteringImportStatus.ExceedsLimits => "Les dialogues approuvés dépassent les limites d’importation. Saisissez votre texte manuellement.",
        _ => "L’importation crée une copie modifiable du dialogue, sans toucher au scénario."
    };

    private static string Pressed(bool value) => value ? "true" : "false";
    private static string KindLabel(LetteringKind kind) => kind == LetteringKind.Speech ? "Bulle" : "Cartouche";
    private static string SlotStyle(BoardTemplateSlot slot) =>
        $"grid-row: {slot.Row + 1} / span {slot.RowSpan}; grid-column: {slot.Column + 1} / span {slot.ColumnSpan}";
    private static string PointStyle(int x, int y) => FormattableString.Invariant($"left:{x / 10m}%;top:{y / 10m}%");
    private static string BoxStyle(LetteringBox box) =>
        FormattableString.Invariant($"{PointStyle(box.X, box.Y)};width:{box.Width / 10m}%;height:{box.Height / 10m}%");

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
