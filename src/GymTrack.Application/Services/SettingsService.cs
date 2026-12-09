using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Domain.Entities;

namespace GymTrack.Application.Services;

/// <summary>Configurações do usuário, com cache em memória e evento de alteração.</summary>
public sealed class SettingsService(IUnitOfWorkFactory uowFactory, IClock clock)
{
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private UserSettings? _cache;

    /// <summary>Disparado após salvar. Pode ocorrer em uma thread de segundo plano (veja <see cref="Background"/>).</summary>
    public event EventHandler<UserSettings>? Changed;

    /// <summary>Última configuração carregada (padrões, se ainda não carregada).</summary>
    public UserSettings Current => _cache ?? new UserSettings();

    public async Task<UserSettings> GetAsync(CancellationToken ct = default)
    {
        if (_cache is not null) return _cache;
        await using var uow = await uowFactory.CreateAsync();
        _cache = await uow.Settings.GetAsync(ct);
        return _cache;
    }

    public async Task<UserSettings> UpdateAsync(Action<UserSettings> change, CancellationToken ct = default)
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

    private async Task<UserSettings> UpdateCoreAsync(Action<UserSettings> change, CancellationToken ct)
    {
        await using var uow = await uowFactory.CreateAsync();
        var settings = await uow.Settings.GetAsync(ct);
        change(settings);
        new Validator()
            .Range(settings.DefaultRestSeconds, "Descanso padrão (s)", 0, 1800)
            .Range(settings.WeightIncrementKg, "Incremento de carga", 0.25m, 50m)
            .Must(Enum.IsDefined(settings.WeightUnit), "Unidade inválida.")
            .Must(Enum.IsDefined(settings.Theme), "Tema inválido.")
            .ThrowIfInvalid();
        settings.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        _cache = settings;
        Changed?.Invoke(this, settings);
        return settings;
    }

    /// <summary>Descarta o cache (ex.: após restaurar um backup).</summary>
    public void Invalidate() => _cache = null;
}
