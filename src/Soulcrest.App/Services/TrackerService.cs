namespace Soulcrest.App.Services;

/// <summary>Switches the passive loot source on and off.</summary>
public sealed class TrackerService(SettingsService settings, Network.INetworkLootSource? network = null) : IDisposable
{
    private readonly object _gate = new();
    private bool _requested;
    public bool Running { get { lock (_gate) return _requested && (network?.Running ?? false); } }
    public string Status => network?.Status ?? "Netzwerk-Quelle nicht verfügbar.";
    public bool StatusIsError => network?.StatusIsError ?? true;
    public Network.INetworkLootSource? Network => network;
    public event Action? Changed;
    public void StartIfEnabled()
    {
        if (settings.Current.LootTrackingEnabled) StartCore();
    }
    public void Start()
    {
        settings.Update(s => s.LootTrackingEnabled = true);
        StartCore();
    }
    private void StartCore()
    {
        if (network is null) return;
        lock (_gate) _requested = true;
        network.Changed -= OnChanged;
        network.Changed += OnChanged;
        if (!network.Running) network.Start();
        Changed?.Invoke();
    }
    public void Stop()
    {
        settings.Update(s => s.LootTrackingEnabled = false);
        lock (_gate) _requested = false;
        network?.Stop();
        Changed?.Invoke();
    }
    private void OnChanged() => Changed?.Invoke();
    public void Dispose()
    {
        lock (_gate) _requested = false;
        if (network is null) return;
        network.Changed -= OnChanged;
        network?.Stop(); // Preserve the user's preference on shutdown.
    }
}
