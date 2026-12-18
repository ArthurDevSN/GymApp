using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Services;
using GymTrack.Application.Text;

namespace GymTrack.Desktop.Services;

/// <summary>
/// Cronômetro de descanso. O tempo restante é sempre calculado a partir do horário de término (UTC),
/// então continua correto com a janela minimizada ou depois de fechar e abrir o app.
/// Pertence ao perfil que o iniciou: ao entrar em outro perfil, ele é encerrado.
/// </summary>
public sealed partial class RestTimerService : ObservableObject
{
    private const string PrefEnds = "rest.endsAtUtcTicks";
    private const string PrefPaused = "rest.pausedRemainingMs";
    private const string PrefTotal = "rest.totalSeconds";
    private const string PrefLabel = "rest.label";
    private const string PrefProfile = "rest.profileId";

    private readonly RestAlerts _alerts;
    private readonly SettingsService _settings;
    private readonly ICurrentProfile _profile;
    private DispatcherTimer? _ticker;
    private DateTime? _endsAtUtc;
    private int? _pausedRemainingMs;
    private int _originalSeconds;

    public RestTimerService(RestAlerts alerts, SettingsService settings, ICurrentProfile profile)
    {
        _alerts = alerts;
        _settings = settings;
        _profile = profile;
    }

    public event EventHandler? Finished;

    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool IsPaused { get; set; }
    [ObservableProperty] public partial int TotalSeconds { get; set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(RemainingText))] public partial int RemainingSeconds { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string Label { get; set; } = "";

    public string RemainingText => Labels.Clock(TimeSpan.FromSeconds(Math.Max(0, RemainingSeconds)));

    public void Start(int seconds, string label)
    {
        if (seconds <= 0) return;
        _originalSeconds = seconds;
        TotalSeconds = seconds;
        Label = label;
        _pausedRemainingMs = null;
        _endsAtUtc = DateTime.UtcNow.AddSeconds(seconds);
        IsPaused = false;
        IsActive = true;
        Persist();
        EnsureTicker();
        Tick();
    }

    public void TogglePause()
    {
        if (!IsActive) return;
        if (IsPaused)
        {
            _endsAtUtc = DateTime.UtcNow.AddMilliseconds(_pausedRemainingMs ?? 0);
            _pausedRemainingMs = null;
            IsPaused = false;
        }
        else
        {
            _pausedRemainingMs = (int)Math.Max(0, (_endsAtUtc!.Value - DateTime.UtcNow).TotalMilliseconds);
            _endsAtUtc = null;
            IsPaused = true;
        }
        Persist();
        Tick();
    }

    public void Add(int seconds)
    {
        if (!IsActive) return;
        TotalSeconds += seconds;
        if (IsPaused) _pausedRemainingMs = (_pausedRemainingMs ?? 0) + seconds * 1000;
        else _endsAtUtc = _endsAtUtc!.Value.AddSeconds(seconds);
        Persist();
        Tick();
    }

    public void Restart()
    {
        if (_originalSeconds > 0) Start(_originalSeconds, Label);
    }

    public void Cancel() => Stop();

    /// <summary>
    /// Ao entrar num perfil: restaura o cronômetro dele (após reabrir o app) ou encerra o de outro perfil.
    /// </summary>
    public void Restore(Guid profileId)
    {
        // Sem dono: cronômetro gravado pela versão anterior aos perfis, quando só existia o Perfil principal.
        var owner = Preferences.Default.Get(PrefProfile, "");
        if (owner.Length > 0 && (!Guid.TryParse(owner, out var ownerId) || ownerId != profileId))
        {
            Cancel();
            return;
        }

        var total = Preferences.Default.Get(PrefTotal, 0);
        if (total <= 0) return;
        Label = Preferences.Default.Get(PrefLabel, "");
        TotalSeconds = total;
        _originalSeconds = total;
        var paused = Preferences.Default.Get(PrefPaused, -1);
        var ends = Preferences.Default.Get(PrefEnds, 0L);
        if (paused >= 0)
        {
            _pausedRemainingMs = paused;
            IsPaused = true;
            IsActive = true;
        }
        else if (ends > 0 && new DateTime(ends, DateTimeKind.Utc) > DateTime.UtcNow)
        {
            _endsAtUtc = new DateTime(ends, DateTimeKind.Utc);
            IsActive = true;
            IsPaused = false;
        }
        else
        {
            ClearPersisted();
            return;
        }
        EnsureTicker();
        Tick();
    }

    private void EnsureTicker()
    {
        if (_ticker is not null) return;
        // Este construtor já inicia o timer.
        _ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, Dispatcher.UIThread, (_, _) => Tick());
    }

    private void Tick()
    {
        if (!IsActive) return;
        var remainingMs = IsPaused ? _pausedRemainingMs ?? 0 : (_endsAtUtc!.Value - DateTime.UtcNow).TotalMilliseconds;
        RemainingSeconds = (int)Math.Ceiling(Math.Max(0, remainingMs) / 1000d);
        Progress = TotalSeconds <= 0 ? 0 : Math.Clamp(1 - remainingMs / (TotalSeconds * 1000d), 0, 1);
        if (!IsPaused && remainingMs <= 0) Complete();
    }

    private void Complete()
    {
        var label = Label;
        Stop();
        var s = _settings.Current;
        _alerts.Notify(label, s.SoundEnabled, s.NotificationsEnabled);
        Finished?.Invoke(this, EventArgs.Empty);
    }

    private void Stop()
    {
        IsActive = false;
        IsPaused = false;
        _endsAtUtc = null;
        _pausedRemainingMs = null;
        RemainingSeconds = 0;
        Progress = 0;
        _ticker?.Stop();
        _ticker = null;
        ClearPersisted();
    }

    private void Persist()
    {
        Preferences.Default.Set(PrefTotal, TotalSeconds);
        Preferences.Default.Set(PrefLabel, Label);
        Preferences.Default.Set(PrefPaused, _pausedRemainingMs ?? -1);
        Preferences.Default.Set(PrefEnds, _endsAtUtc?.Ticks ?? 0L);
        if (_profile.ProfileId is { } profileId) Preferences.Default.Set(PrefProfile, profileId.ToString());
    }

    private static void ClearPersisted()
    {
        Preferences.Default.Remove(PrefTotal);
        Preferences.Default.Remove(PrefLabel);
        Preferences.Default.Remove(PrefPaused);
        Preferences.Default.Remove(PrefEnds);
        Preferences.Default.Remove(PrefProfile);
    }
}
