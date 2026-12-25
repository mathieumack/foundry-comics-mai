using MaiImageGenerator.Web.Models;

namespace MaiImageGenerator.Web.Services;

public sealed class DictationSession(SpeechApiClient client) : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private Task<SpeechCapabilities>? capabilities;
    public string? ActiveId { get; private set; }
    public event Action? Changed;

    public Task<SpeechCapabilities> CapabilitiesAsync(CancellationToken token) =>
        (capabilities ??= client.GetCapabilitiesAsync(lifetime.Token)).WaitAsync(token);

    public bool TryAcquire(string id)
    {
        if (ActiveId is not null) return false;
        ActiveId = id;
        Changed?.Invoke();
        return true;
    }

    public void Release(string id)
    {
        if (ActiveId != id) return;
        ActiveId = null;
        Changed?.Invoke();
    }

    public void Dispose() { lifetime.Cancel(); lifetime.Dispose(); }
}
