using System.Collections.Concurrent;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>
/// Perfil ativo lido pela fábrica de unidades de trabalho. Só o <see cref="ProfileSession"/> o altera
/// (a separação evita a dependência circular entre a sessão e a fábrica).
/// </summary>
public sealed class CurrentProfile : ICurrentProfile
{
    private readonly Lock _lock = new();
    private Guid? _profileId;

    public Guid? ProfileId
    {
        get { lock (_lock) return _profileId; }
    }

    public event EventHandler? Changed;

    internal void Set(Guid? profileId)
    {
        lock (_lock)
        {
            if (_profileId == profileId) return;
            _profileId = profileId;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Abertura e troca de perfil: decide a primeira tela, confere o PIN (com espera após tentativas erradas),
/// pausa o treino em andamento do perfil anterior e recarrega as preferências do novo perfil.
/// </summary>
public sealed class ProfileSession(CurrentProfile current, IUnitOfWorkFactory uowFactory, SettingsService settings, IClock clock)
{
    private const int FreeAttempts = 5;
    private static readonly TimeSpan FirstLockout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, (int Failures, DateTime LockedUntil)> _attempts = new();

    public Guid? ProfileId => current.ProfileId;

    /// <summary>Nome, iniciais e foto do perfil ativo (avatar).</summary>
    public ProfileSummary? Active { get; private set; }

    /// <summary>
    /// Disparado depois de trocar de perfil, de sair dele ou de editar o perfil ativo (nome, foto, PIN).
    /// Pode ocorrer em uma thread de segundo plano.
    /// </summary>
    public event EventHandler? Changed;

    public async Task<ProfileStart> GetStartAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var profiles = await uow.Profiles.ListAsync(ct);
        if (profiles.Count == 0) return new ProfileStart(ProfileStartStep.CreateFirstProfile, null);

        var device = await uow.Settings.GetDeviceAsync(ct);
        var last = profiles.FirstOrDefault(p => p.Id == device.ActiveProfileId)
                   ?? profiles.OrderByDescending(p => p.LastUsedAt ?? p.CreatedAt).First();
        var summary = ProfileService.ToSummary(last, isActive: false);
        if (device.AskProfileOnStart && profiles.Count > 1) return new ProfileStart(ProfileStartStep.ChooseProfile, summary);
        return new ProfileStart(last.HasPin ? ProfileStartStep.Unlock : ProfileStartStep.Ready, summary);
    }

    /// <summary>
    /// Entra no perfil. Perfil com PIN exige o PIN (exceto se já for o ativo). O treino em andamento do perfil
    /// anterior é pausado: ele continua no histórico daquele perfil e pode ser retomado ao voltar.
    /// </summary>
    public async Task<PinAttemptResult> ActivateAsync(Guid profileId, string? pin = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            Profile profile;
            await using (var uow = await uowFactory.CreateAsync())
                profile = await uow.Profiles.GetAsync(profileId, ct) ?? throw new NotFoundException("Perfil não encontrado.");

            if (profile.HasPin && profileId != current.ProfileId)
            {
                var check = CheckSecret(profile.Id, () => PinHasher.Verify(pin, profile.PinHash));
                if (!check.Success) return check;
            }
            await SwitchCoreAsync(profile, ct);
            return PinAttemptResult.Ok;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>"Esqueci o PIN": o código de recuperação remove o PIN e entra no perfil.</summary>
    public async Task<PinAttemptResult> UnlockWithRecoveryCodeAsync(Guid profileId, string recoveryCode, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var uow = await uowFactory.CreateForProfileAsync(profileId);
            var profile = await uow.Profiles.GetAsync(profileId, ct) ?? throw new NotFoundException("Perfil não encontrado.");
            if (profile.HasPin)
            {
                var check = CheckSecret(profile.Id,
                    () => PinHasher.Verify(PinHasher.NormalizeRecoveryCode(recoveryCode), profile.RecoveryCodeHash));
                if (!check.Success) return check;
                profile.PinHash = null;
                profile.RecoveryCodeHash = null;
                profile.UpdatedAt = clock.UtcNow;
                await uow.SaveChangesAsync(ct);
            }
            await SwitchCoreAsync(profile, ct);
            return PinAttemptResult.Ok;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Confere o PIN de um perfil sem trocar de perfil (ex.: confirmar uma exclusão), com a mesma espera.</summary>
    public PinAttemptResult VerifyPin(Profile profile, string? pin) =>
        profile.HasPin ? CheckSecret(profile.Id, () => PinHasher.Verify(pin, profile.PinHash)) : PinAttemptResult.Ok;

    /// <summary>Sai do perfil ativo sem entrar em outro (ex.: o perfil ativo foi excluído e o próximo tem PIN).</summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            current.Set(null);
            Active = null;
            settings.Invalidate();
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Atualiza nome e foto do perfil ativo depois de uma edição.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (current.ProfileId is not { } id) return;
        await using (var uow = await uowFactory.CreateAsync())
        {
            if (await uow.Profiles.GetAsync(id, ct) is not { } profile || profile.Id != current.ProfileId) return;
            Active = ProfileService.ToSummary(profile, isActive: true);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task SwitchCoreAsync(Profile profile, CancellationToken ct)
    {
        if (profile.Id == current.ProfileId)
        {
            Active = ProfileService.ToSummary(profile, isActive: true);
            return;
        }

        var now = clock.UtcNow;
        // Perfil anterior: o ativo agora ou, na abertura do app (escolha ou PIN), o último usado no aparelho.
        var previous = current.ProfileId ?? await LastUsedProfileIdAsync(ct);
        if (previous is { } previousId && previousId != profile.Id)
        {
            await using var uow = await uowFactory.CreateForProfileAsync(previousId);
            if (await uow.Sessions.GetActiveAsync(ct) is { Status: SessionStatus.InProgress } session)
            {
                session.Pause(now);
                await uow.SaveChangesAsync(ct);
            }
        }

        await using (var uow = await uowFactory.CreateForProfileAsync(profile.Id))
        {
            var tracked = await uow.Profiles.GetAsync(profile.Id, ct) ?? throw new NotFoundException("Perfil não encontrado.");
            tracked.LastUsedAt = now;
            var device = await uow.Settings.GetDeviceAsync(ct);
            device.ActiveProfileId = profile.Id;
            device.UpdatedAt = now;
            await uow.Settings.GetAsync(ct); // cria as preferências do perfil, se faltarem
            await uow.SaveChangesAsync(ct);
            profile = tracked;
        }

        current.Set(profile.Id);
        Active = ProfileService.ToSummary(profile, isActive: true);
        _attempts.TryRemove(profile.Id, out _);
        await settings.ReloadAsync(ct);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task<Guid?> LastUsedProfileIdAsync(CancellationToken ct)
    {
        await using var uow = await uowFactory.CreateAsync();
        return (await uow.Settings.GetDeviceAsync(ct)).ActiveProfileId;
    }

    private PinAttemptResult CheckSecret(Guid profileId, Func<bool> verify)
    {
        var now = clock.UtcNow;
        var state = _attempts.GetValueOrDefault(profileId);
        if (state.LockedUntil > now) return new PinAttemptResult(false, state.LockedUntil - now);
        if (verify())
        {
            _attempts.TryRemove(profileId, out _);
            return PinAttemptResult.Ok;
        }

        var failures = state.Failures + 1;
        TimeSpan? wait = null;
        if (failures >= FreeAttempts)
        {
            var factor = Math.Pow(2, failures - FreeAttempts);
            wait = TimeSpan.FromTicks((long)Math.Min(MaxLockout.Ticks, FirstLockout.Ticks * factor));
        }
        _attempts[profileId] = (failures, wait is { } w ? now + w : DateTime.MinValue);
        return new PinAttemptResult(false, wait);
    }
}
