using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Domain.Entities;

namespace GymTrack.Application.Services;

/// <summary>
/// Preferências do perfil ativo, com cache em memória (descartado na troca de perfil) e evento de alteração,
/// e o estado do aparelho (último backup, perguntar o perfil ao abrir, aviso de perfis).
/// </summary>
public sealed class SettingsService
{
    private readonly IUnitOfWorkFactory _uowFactory;
    private readonly IClock _clock;
    private readonly ICurrentProfile _currentProfile;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Lock _cacheLock = new();
    private ProfileSettings? _cache;
    private Guid? _cacheProfileId;

    public SettingsService(IUnitOfWorkFactory uowFactory, IClock clock, ICurrentProfile currentProfile)
    {
        _uowFactory = uowFactory;
        _clock = clock;
        _currentProfile = currentProfile;
        _currentProfile.Changed += (_, _) => Invalidate();
    }

    /// <summary>Disparado após salvar ou recarregar. Pode ocorrer em uma thread de segundo plano (veja <see cref="Background"/>).</summary>
    public event EventHandler<ProfileSettings>? Changed;

    /// <summary>Última configuração carregada do perfil ativo (padrões, se ainda não carregada ou sem perfil).</summary>
    public ProfileSettings Current
    {
        get
        {
            lock (_cacheLock)
                return _cache is not null && _cacheProfileId == _currentProfile.ProfileId ? _cache : new ProfileSettings();
        }
    }

    public async Task<ProfileSettings> GetAsync(CancellationToken ct = default)
    {
        var profileId = _currentProfile.ProfileId;
        lock (_cacheLock)
            if (_cache is not null && _cacheProfileId == profileId) return _cache;
        if (profileId is null) return new ProfileSettings();

        await using var uow = await _uowFactory.CreateAsync();
        // As preferências nascem com o perfil (criação, migração ou troca); sem elas, valem os padrões.
        var settings = await uow.Settings.GetAsync(ct);
        Store(settings, uow.ProfileId);
        return settings;
    }

    /// <summary>Recarrega as preferências do perfil ativo e avisa os assinantes (troca de perfil, restauração).</summary>
    public async Task<ProfileSettings> ReloadAsync(CancellationToken ct = default)
    {
        Invalidate();
        var settings = await GetAsync(ct);
        Changed?.Invoke(this, settings);
        return settings;
    }

    public async Task<ProfileSettings> UpdateAsync(Action<ProfileSettings> change, CancellationToken ct = default)
    {
        // Alterações rápidas em sequência (ex.: vários interruptores) são gravadas na ordem em que foram feitas.
        await _writeGate.WaitAsync(ct);
        try
        {
            return await UpdateCoreAsync(change, ct);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<ProfileSettings> UpdateCoreAsync(Action<ProfileSettings> change, CancellationToken ct)
    {
        await using var uow = await _uowFactory.CreateAsync();
        var settings = await uow.Settings.GetAsync(ct);
        change(settings);
        var validator = new Validator()
            .Range(settings.DefaultRestSeconds, "Descanso padrão (s)", 0, 1800)
            .Range(settings.WeightIncrementKg, "Incremento de carga", 0.25m, 50m)
            .Must(Enum.IsDefined(settings.WeightUnit), "Unidade inválida.")
            .Must(Enum.IsDefined(settings.Theme), "Tema inválido.")
            .Must(Domain.Services.DashboardLayout.IsValid(settings.DashboardCards, settings.DashboardIndicators), "Cartões do Início inválidos.");
        foreach (var message in settings.InvalidGoals().Concat(settings.InvalidLoadingTools()))
            validator.Must(false, message);
        validator.ThrowIfInvalid();
        settings.UpdatedAt = _clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        Store(settings, uow.ProfileId);
        Changed?.Invoke(this, settings);
        return settings;
    }

    /// <summary>Metas diárias do perfil ativo (nulas = sem meta).</summary>
    public async Task<Models.DailyGoals> GetGoalsAsync(CancellationToken ct = default) =>
        Models.DailyGoals.From(await GetAsync(ct));

    /// <summary>Grava as metas diárias do perfil ativo. Metas vazias ficam sem valor: nada é calculado automaticamente.</summary>
    public Task<ProfileSettings> UpdateGoalsAsync(Models.DailyGoals goals, CancellationToken ct = default) =>
        UpdateAsync(goals.ApplyTo, ct);

    /// <summary>Estado do aparelho (não depende do perfil).</summary>
    public async Task<DeviceSettings> GetDeviceAsync(CancellationToken ct = default)
    {
        await using var uow = await _uowFactory.CreateAsync();
        return await uow.Settings.GetDeviceAsync(ct);
    }

    public async Task<DeviceSettings> UpdateDeviceAsync(Action<DeviceSettings> change, CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct);
        try
        {
            await using var uow = await _uowFactory.CreateAsync();
            var device = await uow.Settings.GetDeviceAsync(ct);
            change(device);
            device.UpdatedAt = _clock.UtcNow;
            await uow.SaveChangesAsync(ct);
            return device;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>Descarta o cache (ex.: após restaurar um backup ou trocar de perfil).</summary>
    public void Invalidate()
    {
        lock (_cacheLock)
        {
            _cache = null;
            _cacheProfileId = null;
        }
    }

    private void Store(ProfileSettings settings, Guid? profileId)
    {
        lock (_cacheLock)
        {
            // Uma troca de perfil no meio da leitura não deixa o cache com as preferências do perfil anterior.
            if (profileId != _currentProfile.ProfileId) return;
            _cache = settings;
            _cacheProfileId = profileId;
        }
    }
}
