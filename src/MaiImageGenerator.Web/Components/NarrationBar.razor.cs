using System.Globalization;
using System.Text.Json;
using MaiImageGenerator.Web.Models;
using MaiImageGenerator.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace MaiImageGenerator.Web.Components;

public partial class NarrationBar
{
    [Parameter, EditorRequired] public NarrationSource Source { get; set; } = default!;
    [Parameter, EditorRequired] public string IdPrefix { get; set; } = string.Empty;
    [Parameter] public string? ContentVersion { get; set; }
    [Parameter] public string? DisabledReason { get; set; }
    [Parameter] public bool HasSavedText { get; set; } = true;
    [Parameter] public bool AnnounceStatus { get; set; } = true;
    [Parameter] public EventCallback<string?> AnnouncementChanged { get; set; }
    private string? lastAnnouncement;

    private readonly string id = $"narration-{Guid.NewGuid():N}";
    private SpeechApiClient? Speech;
    private DictationSession? Session;
    private string buttonId => id + "-play";
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? planCancellation, playbackCancellation;
    private DotNetObjectReference<NarrationBar>? callback;
    private NarrationSource? loadedSource;
    private string? loadedVersion, error, announcement, playbackUnavailable;
    private NarrationPlanResponse? plan;
    private IReadOnlyList<string> locales = [];
    private string locale = "fr-FR";
    private double rate = 1;
    private int run, planRevision, planUnitCount;
    private int? currentUnit;
    private bool disposed, registered, transcriptLoading, capabilitiesLoaded, savedText;
    private NarrationState state;
    private TaskCompletionSource<bool>? clipEnded, resumed;
    private readonly Dictionary<string, byte[]> cache = [];
    private readonly Queue<string> cacheOrder = [];
    private long cacheBytes;
    private Task<ClipResult>? ahead;
    private int? aheadNumber;

    protected override void OnInitialized()
    {
        // Like dictation, static host renderers need not configure browser-only API services.
        // The interactive application always registers these authenticated services in Program.
        Speech = Services.GetService<SpeechApiClient>();
        Session = Services.GetService<DictationSession>();
        Navigation.LocationChanged += LocationChanged;
    }

    protected override async Task OnParametersSetAsync()
    {
        if (Source != loadedSource || ContentVersion != loadedVersion || savedText != HasSavedText)
        {
            await StopAsync();
            loadedSource = Source;
            loadedVersion = ContentVersion;
            savedText = HasSavedText;
            cache.Clear();
            cacheOrder.Clear();
            cacheBytes = 0;
            await LoadPlanAsync();
        }
        else if (DisabledReason is not null && state != NarrationState.Idle) await StopAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        var status = transcriptLoading ? "Chargement de la transcription…" : announcement;
        if (lastAnnouncement != status)
        {
            lastAnnouncement = status;
            await AnnouncementChanged.InvokeAsync(status);
        }
        if (registered || disposed) return;
        try
        {
            callback ??= DotNetObjectReference.Create(this);
            rate = await JS.InvokeAsync<double>("maiNarration.register", lifetime.Token, id, buttonId, callback);
            registered = true;
        }
        catch (OperationCanceledException) when (disposed) { return; }
        catch (JSException) { playbackUnavailable = error = NarrationApiException.MessageFor("narration_unavailable"); registered = true; }
        if (!disposed) StateHasChanged();
    }

    private async Task LoadPlanAsync()
    {
        planCancellation?.Cancel();
        planCancellation?.Dispose();
        planCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = planCancellation.Token;
        var revision = ++planRevision;
        var source = Source;
        plan = null;
        error = null;
        transcriptLoading = HasSavedText;
        if (Speech is null || Session is null)
        {
            transcriptLoading = false;
            playbackUnavailable = NarrationApiException.MessageFor("narration_unavailable");
            return;
        }
        // Start independently: capability failure/latency must not gate the deterministic transcript GET.
        var capabilities = LoadCapabilitiesAsync(token, revision);
        var requestedLocale = locale;
        try
        {
            if (!HasSavedText) { await capabilities; return; }
            var result = await Speech.GetNarrationPlanAsync(source, locale, token);
            if (disposed || revision != planRevision) return;
            planUnitCount = result.Units.Count;
            plan = result;
            if (plan.Units.Count == 0) error = NarrationApiException.MessageFor("narration_empty", source.IsChapter);
            transcriptLoading = false;
            await InvokeAsync(StateHasChanged);
            await capabilities;
            if (!disposed && revision == planRevision && requestedLocale != locale) await LoadPlanAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (IsFailure(exception))
        {
            await capabilities;
            if (!disposed && revision == planRevision)
            {
                if (requestedLocale != locale) await LoadPlanAsync();
                else error = SafeMessage(exception, source.IsChapter);
            }
        }
        finally { if (revision == planRevision) transcriptLoading = false; }
    }

    private async Task LoadCapabilitiesAsync(CancellationToken token, int revision)
    {
        if (capabilitiesLoaded) return;
        playbackUnavailable = "Chargement des disponibilités audio…";
        try
        {
            // Reuse dictation's shared capabilities cache; older servers can omit Narration.
            var capabilities = await Session!.CapabilitiesAsync(token);
            if (disposed || revision != planRevision) return;
            locales = capabilities.Narration?.Locales ?? [];
            if (locales.Count > 0 && !locales.Contains(locale)) locale = locales.Contains("fr-FR") ? "fr-FR" : locales[0];
            playbackUnavailable = capabilities.Narration?.Enabled == true ? null :
                NarrationApiException.MessageFor("narration_unavailable");
            capabilitiesLoaded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (IsFailure(exception))
        {
            if (!disposed && revision == planRevision) playbackUnavailable = error = NarrationApiException.MessageFor("narration_unavailable");
        }
    }

    private async Task ToggleAsync()
    {
        if (disposed || DisabledReason is not null || playbackUnavailable is not null || plan is null || plan.Units.Count == 0 || !registered) return;
        error = null;
        if (state == NarrationState.Playing)
        {
            state = NarrationState.Paused;
            resumed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try { await JS.InvokeVoidAsync("maiNarration.pause", id, run); }
            catch (JSException) { await FailAsync("playback_error"); return; }
            announcement = "Lecture en pause.";
            return;
        }
        if (state == NarrationState.Paused)
        {
            try
            {
                var result = await JS.InvokeAsync<string>("maiNarration.resume", id, run);
                if (result is not ("playing" or "ended")) { await FailAsync(result); return; }
                state = NarrationState.Playing;
                resumed?.TrySetResult(true);
                announcement = UnitAnnouncement();
            }
            catch (JSException) { await FailAsync("playback_error"); }
            return;
        }
        if (state == NarrationState.Loading) return;
        playbackCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        state = NarrationState.Loading;
        var thisRun = ++run;
        var playlist = Source.PanelNumber is { } number ? plan with { Units = plan.Units.Where(unit => unit.Number == number).ToArray() } : plan;
        _ = PlayAsync(playlist, Source, thisRun, playbackCancellation.Token); // All failures are observed in PlayAsync.
    }

    private async Task PlayAsync(NarrationPlanResponse playlist, NarrationSource source, int thisRun, CancellationToken token)
    {
        try
        {
            // The capture listener already called Audio.play() synchronously in the native gesture.
            var prepared = await JS.InvokeAsync<string>("maiNarration.prepare", token, id, thisRun);
            if (prepared != "ready") { if (thisRun == run) await FailAsync(prepared); return; }
            for (var index = 0; index < playlist.Units.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                if (state == NarrationState.Paused && resumed is not null) await resumed.Task.WaitAsync(token);
                var unit = playlist.Units[index];
                state = NarrationState.Loading;
                currentUnit = unit.Number;
                clipEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await InvokeAsync(StateHasChanged);
                var clip = aheadNumber == unit.Number && ahead is not null ? await ahead : await FetchClipAsync(source, playlist, unit, token);
                token.ThrowIfCancellationRequested();
                if (thisRun != run || disposed) return;
                ahead = null;
                aheadNumber = null;
                if (clip.Error is not null) throw clip.Error;
                using var stream = new MemoryStream(clip.Bytes!, writable: false);
                using var reference = new DotNetStreamReference(stream);
                var result = await JS.InvokeAsync<string>("maiNarration.play", token, id, thisRun, reference);
                token.ThrowIfCancellationRequested();
                if (thisRun != run) return;
                if (result != "playing") { await FailAsync(result); return; }
                state = NarrationState.Playing;
                announcement = UnitAnnouncement();
                await InvokeAsync(StateHasChanged);
                await JS.InvokeVoidAsync("maiNarration.follow", token, $"{IdPrefix}-unit-{unit.Number}");
                if (index + 1 < playlist.Units.Count)
                {
                    aheadNumber = playlist.Units[index + 1].Number;
                    ahead = FetchClipAsync(source, playlist, playlist.Units[index + 1], token);
                }
                await clipEnded.Task.WaitAsync(token);
            }
            if (thisRun == run) await StopAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (IsFailure(exception))
        {
            if (!disposed && thisRun == run)
            {
                var message = SafeMessage(exception, source.IsChapter);
                await StopAsync();
                error = message;
            }
        }
        finally { if (!disposed) await InvokeAsync(StateHasChanged); }
    }

    private async Task<ClipResult> FetchClipAsync(NarrationSource source, NarrationPlanResponse playlist, NarrationUnitResponse unit, CancellationToken token)
    {
        var key = $"{playlist.Hash}/{unit.Number}/{unit.Hash}";
        if (cache.TryGetValue(key, out var saved)) return new(saved, null);
        try
        {
            // PlanHash is the entire plan's hash, never the unit hash (also in single-panel mode).
            var bytes = await Speech!.GetNarrationAudioAsync(source, new(unit.Number, playlist.Locale, playlist.Hash), token);
            token.ThrowIfCancellationRequested();
            while (cacheOrder.Count > 0 && (cache.Count >= 16 || cacheBytes + bytes.Length > 16 * 1024 * 1024))
            {
                var old = cacheOrder.Dequeue();
                if (cache.Remove(old, out var removed)) cacheBytes -= removed.Length;
            }
            cache[key] = bytes;
            cacheOrder.Enqueue(key);
            cacheBytes += bytes.Length;
            return new(bytes, null);
        }
        catch (Exception exception) when (IsFailure(exception)) { return new(null, exception); } // Observed; surfaced if this unit is requested.
    }

    private string UnitAnnouncement() => currentUnit is null ? string.Empty : Source.IsChapter
        ? $"Lecture du passage {currentUnit} sur {plan?.Units.Count}."
        : $"Lecture de la case {currentUnit} sur {planUnitCount}.";

    [JSInvokable] public Task OnClipEnded(int thisRun) => InvokeAsync(() =>
    {
        if (!disposed && thisRun == run) clipEnded?.TrySetResult(true);
    });

    [JSInvokable] public Task OnInterrupted(int thisRun) => InvokeAsync(async () =>
    {
        if (!disposed && thisRun == run) { await StopAsync(); StateHasChanged(); }
    });

    [JSInvokable] public Task OnPlaybackFailed(int thisRun, string code) => InvokeAsync(async () =>
    {
        if (!disposed && thisRun == run) { await FailAsync(code); StateHasChanged(); }
    });

    private async Task FailAsync(string code)
    {
        await StopAsync();
        error = NarrationApiException.MessageFor(code, Source.IsChapter);
    }

    public async Task StopAsync()
    {
        ++run; // Fence every in-flight HTTP/stream read before awaiting interop.
        playbackCancellation?.Cancel();
        playbackCancellation?.Dispose();
        playbackCancellation = null;
        clipEnded?.TrySetResult(false);
        resumed?.TrySetResult(false);
        ahead = null;
        aheadNumber = null;
        state = NarrationState.Idle;
        currentUnit = null;
        announcement = null;
        if (registered)
        {
            try { await JS.InvokeVoidAsync("maiNarration.stop", id); }
            catch (JSDisconnectedException) { /* The page and its transient audio have gone away. */ }
            catch (JSException) { if (!disposed) error = NarrationApiException.MessageFor("playback_error"); }
        }
    }

    private async Task SetRateAsync(ChangeEventArgs args)
    {
        if (!double.TryParse(args.Value?.ToString(), CultureInfo.InvariantCulture, out var value) ||
            value is not (0.75 or 1 or 1.25 or 1.5 or 2)) return;
        rate = value;
        try { await JS.InvokeVoidAsync("maiNarration.setRate", id, rate); }
        catch (JSException) { error = NarrationApiException.MessageFor("playback_error"); }
    }

    private async Task SetLocaleAsync(ChangeEventArgs args)
    {
        var value = args.Value?.ToString();
        if (value is null || !locales.Contains(value) || locale == value) return;
        await StopAsync();
        locale = value;
        cache.Clear();
        cacheOrder.Clear();
        cacheBytes = 0;
        await LoadPlanAsync();
    }

    private void LocationChanged(object? sender, LocationChangedEventArgs args)
    {
        if (!disposed) _ = InvokeAsync(StopAsync);
    }

    private static bool IsFailure(Exception exception) => exception is NarrationApiException or SpeechApiException or
        HttpRequestException or JsonException or JSException or AccessTokenNotAvailableException or OperationCanceledException;
    private static string SafeMessage(Exception exception, bool chapter) => exception is NarrationApiException narration
        ? narration.Message : NarrationApiException.MessageFor(exception is JSException ? "playback_error" : "narration_unavailable", chapter);
    private sealed record ClipResult(byte[]? Bytes, Exception? Error);

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        Navigation.LocationChanged -= LocationChanged;
        lifetime.Cancel();
        planCancellation?.Cancel();
        await StopAsync();
        if (registered)
        {
            try { await JS.InvokeVoidAsync("maiNarration.dispose", id); }
            catch (JSDisconnectedException) { /* Browser lifecycle has already released the player. */ }
            catch (JSException) { Console.Error.WriteLine("Narration player cleanup could not reach the browser."); }
        }
        callback?.Dispose();
        planCancellation?.Dispose();
        lifetime.Dispose();
        cache.Clear();
        cacheOrder.Clear();
    }
}
