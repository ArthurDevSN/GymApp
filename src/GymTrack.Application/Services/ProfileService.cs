using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Sync;
using GymTrack.Application.Text;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Services;

/// <summary>
/// Perfis locais: listar, criar, editar, foto, PIN (D1) e exclusão definitiva com confirmação (D4).
/// Editar exige estar no perfil; excluir exige o nome digitado e o PIN do perfil, se houver.
/// </summary>
public sealed class ProfileService(
    IUnitOfWorkFactory uowFactory,
    IClock clock,
    IMediaStorage mediaStorage,
    ProfileSession session,
    SettingsService settings,
    SyncService sync)
{
    public async Task<IReadOnlyList<ProfileSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var active = session.ProfileId;
        return (await uow.Profiles.ListAsync(ct)).Select(p => ToSummary(p, p.Id == active)).ToList();
    }

    public async Task<Profile?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Profiles.GetAsync(id, ct);
    }

    /// <summary>
    /// Cria um perfil com as preferências do perfil ativo (ou os padrões, no primeiro uso). O peso inicial, se
    /// informado (em kg), vira o primeiro registro de peso do perfil. Não troca de perfil: para entrar nele, use
    /// <see cref="ProfileSession.ActivateAsync"/>.
    /// </summary>
    public async Task<Guid> CreateAsync(ProfileInput input, decimal? initialWeightKg = null, CancellationToken ct = default)
    {
        var template = await settings.GetAsync(ct);
        var unit = input.WeightUnit ?? template.WeightUnit;
        Validate(input, clock.Today, initialWeightKg, unit);
        var now = clock.UtcNow;
        var profile = NewProfile(input.Name, isSample: false, now);
        Apply(profile, input);

        await using var uow = await uowFactory.CreateForProfileAsync(profile.Id);
        if (await uow.Profiles.NameExistsAsync(profile.Name, null, ct))
            throw new ValidationException(["Já existe um perfil com este nome."]);
        AddWithSettings(uow, profile, template, unit);
        if (initialWeightKg is { } kg)
            uow.BodyMeasurements.Add(BodyMeasurementService.NewManual(kg, now, clock.Today, now));
        await uow.SaveChangesAsync(ct);
        return profile.Id;
    }

    internal static Profile NewProfile(string name, bool isSample, DateTime now) => new()
    {
        Name = name.Trim(),
        IsSample = isSample,
        CreatedAt = now,
        UpdatedAt = now
    };

    /// <summary>
    /// Inclui o perfil com as preferências copiadas de <paramref name="template"/> (na unidade de trabalho dele) e,
    /// se informada, a unidade de peso escolhida na criação.
    /// </summary>
    internal static void AddWithSettings(IUnitOfWork uow, Profile profile, ProfileSettings template, WeightUnit? unit = null)
    {
        var profileSettings = new ProfileSettings { ProfileId = profile.Id, UpdatedAt = profile.CreatedAt };
        profileSettings.CopyPreferencesFrom(template);
        if (unit is { } chosen) profileSettings.WeightUnit = chosen;
        uow.Profiles.Add(profile);
        uow.Profiles.AddSettings(profileSettings);
    }

    public async Task UpdateAsync(Guid id, ProfileInput input, CancellationToken ct = default)
    {
        Validate(input, clock.Today);
        await using var uow = await uowFactory.CreateAsync();
        var profile = await GetEditableAsync(uow, id, ct);
        if (await uow.Profiles.NameExistsAsync(input.Name.Trim(), id, ct))
            throw new ValidationException(["Já existe um perfil com este nome."]);
        profile.Name = input.Name.Trim();
        Apply(profile, input);
        profile.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        // A unidade fica nas preferências do perfil (as mesmas de Configurações).
        if (input.WeightUnit is { } unit && (await settings.GetAsync(ct)).WeightUnit != unit)
            await settings.UpdateAsync(s => s.WeightUnit = unit, ct);
        await session.RefreshAsync(ct);
    }

    /// <summary>
    /// Resumo individual do perfil ativo: dados pessoais, metas, corpo e treinos. Só o perfil em uso pode ser
    /// resumido (os outros podem ter PIN).
    /// </summary>
    public async Task<ProfileOverview> GetOverviewAsync(CancellationToken ct = default)
    {
        var id = session.ProfileId ?? throw new DomainException("Entre em um perfil para ver o resumo.");
        await using var uow = await uowFactory.CreateAsync();
        var profile = await uow.Profiles.GetAsync(id, ct) ?? throw new NotFoundException("Perfil não encontrado.");
        var prefs = await uow.Settings.GetAsync(ct);
        var counts = await uow.Profiles.CountDataAsync(id, ct);
        var firstWeight = await uow.BodyMeasurements.GetEarliestAsync(bodyFat: false, ct);
        var latestWeight = await uow.BodyMeasurements.GetLatestAsync(bodyFat: false, ct);
        var latestFat = await uow.BodyMeasurements.GetLatestAsync(bodyFat: true, ct);
        var days = await uow.Sessions.GetSessionDaysAsync(null, null, ct);
        var active = await uow.Programs.GetActiveAsync(ct);
        var today = clock.Today;

        return new ProfileOverview(
            ToSummary(profile, isActive: true),
            profile.BirthDate,
            profile.AgeOn(today),
            profile.BiologicalSex,
            profile.HeightCm,
            profile.Goal,
            profile.ExperienceLevel,
            prefs.WeightUnit,
            DailyGoals.From(prefs),
            profile.CreatedAt,
            firstWeight is null ? null : BodyMeasurementService.ToEntry(firstWeight, clock),
            latestWeight is null ? null : BodyMeasurementService.ToEntry(latestWeight, clock),
            latestFat is null ? null : BodyMeasurementService.ToEntry(latestFat, clock),
            counts.BodyMeasurements,
            counts.MeasurementDays,
            counts.ProgressPhotos,
            days.Count,
            days.Count == 0 ? null : days.Min(d => d.Date),
            days.Count == 0 ? null : days.Max(d => d.Date),
            days.Sum(d => d.DurationSeconds),
            days.Sum(d => d.Volume),
            active?.Name,
            counts.Programs,
            counts.CustomExercises);
    }

    /// <summary>Troca a foto do perfil. A foto anterior é apagada se nada mais a usar.</summary>
    public async Task SetPhotoAsync(Guid id, Stream content, string extension, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var profile = await GetEditableAsync(uow, id, ct);
        var previous = profile.PhotoPath;
        profile.PhotoPath = await mediaStorage.SaveUserImageAsync(content, extension, ct);
        profile.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        await DeleteUnusedFilesAsync(uow, [previous], ct);
        await session.RefreshAsync(ct);
    }

    public async Task RemovePhotoAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var profile = await GetEditableAsync(uow, id, ct);
        var previous = profile.PhotoPath;
        if (previous is null) return;
        profile.PhotoPath = null;
        profile.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        await DeleteUnusedFilesAsync(uow, [previous], ct);
        await session.RefreshAsync(ct);
    }

    /// <summary>Define ou troca o PIN (trocar exige o PIN atual). Devolve um novo código de recuperação.</summary>
    public async Task<PinSetupResult> SetPinAsync(Guid id, string newPin, string? currentPin = null, CancellationToken ct = default)
    {
        if (!PinHasher.IsValidPin(newPin))
            throw new ValidationException([$"O PIN deve ter de {PinHasher.MinPinLength} a {PinHasher.MaxPinLength} números."]);
        await using var uow = await uowFactory.CreateAsync();
        var profile = await GetEditableAsync(uow, id, ct);
        if (profile.IsSample)
            throw new DomainException("O perfil de exemplo não usa PIN.");
        if (profile.HasPin)
            RequirePin(profile, currentPin);

        var recovery = PinHasher.NewRecoveryCode();
        profile.PinHash = PinHasher.Hash(newPin);
        profile.RecoveryCodeHash = PinHasher.Hash(PinHasher.NormalizeRecoveryCode(recovery));
        profile.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        await session.RefreshAsync(ct);
        return new PinSetupResult(recovery);
    }

    public async Task RemovePinAsync(Guid id, string currentPin, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        var profile = await GetEditableAsync(uow, id, ct);
        if (!profile.HasPin) return;
        RequirePin(profile, currentPin);
        profile.PinHash = null;
        profile.RecoveryCodeHash = null;
        profile.UpdatedAt = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        await session.RefreshAsync(ct);
    }

    public async Task<ProfileDataCounts> CountDataAsync(Guid id, CancellationToken ct = default)
    {
        await using var uow = await uowFactory.CreateAsync();
        return await uow.Profiles.CountDataAsync(id, ct);
    }

    /// <summary>
    /// Exclusão definitiva e sem cópia oculta (D4): exige o nome do perfil digitado e o PIN, se houver.
    /// O último perfil não pode ser excluído. Se for o perfil ativo, o app entra no perfil usado mais
    /// recentemente (ou volta à escolha de perfil, se ele tiver PIN).
    /// </summary>
    public async Task DeleteAsync(Guid id, string typedName, string? pin, CancellationToken ct = default)
    {
        Profile profile;
        await using (var uow = await uowFactory.CreateAsync())
            profile = await uow.Profiles.GetAsync(id, ct) ?? throw new NotFoundException("Perfil não encontrado.");
        if (!string.Equals((typedName ?? "").Trim(), profile.Name, StringComparison.CurrentCultureIgnoreCase))
            throw new ValidationException(["Digite o nome do perfil exatamente como aparece para confirmar a exclusão."]);
        RequirePin(profile, pin);
        await DeleteCoreAsync(id, ct);
    }

    /// <summary>Exclusão sem confirmação (a confirmação é de quem chama: <see cref="DeleteAsync"/> ou os dados de exemplo).</summary>
    internal async Task DeleteCoreAsync(Guid id, CancellationToken ct)
    {
        var deletingActive = id == session.ProfileId;
        Profile? next;
        await using (var uow = await uowFactory.CreateAsync())
        {
            var profiles = await uow.Profiles.ListAsync(ct);
            if (profiles.All(p => p.Id != id)) throw new NotFoundException("Perfil não encontrado.");
            if (profiles.Count <= 1)
                throw new DomainException("O último perfil não pode ser excluído. Crie outro perfil antes de excluir este.");

            // Um perfil que sincroniza sai da conta depois de apagado (a cópia na conta continua: ela se exclui à parte).
            IReadOnlyList<string> files = [];
            await sync.DeleteProfileAsync(id, async () =>
                files = await uow.InTransactionAsync(c => uow.Profiles.DeleteWithAllDataAsync(id, c), ct), ct);
            await DeleteUnusedFilesAsync(uow, files, ct);
            next = profiles.Where(p => p.Id != id).OrderByDescending(p => p.LastUsedAt ?? p.CreatedAt).FirstOrDefault();
        }

        if (!deletingActive) return;
        if (next is { HasPin: false }) await session.ActivateAsync(next.Id, ct: ct);
        else await session.SignOutAsync(ct);
    }

    internal static ProfileSummary ToSummary(Profile p, bool isActive) =>
        new(p.Id, p.Name, p.Initials, p.PhotoPath, isActive, p.IsSample, p.HasPin, p.LastUsedAt);

    internal static void Validate(ProfileInput input, DateOnly today) =>
        Validate(input, today, initialWeightKg: null, WeightUnit.Kg);

    private static void Validate(ProfileInput input, DateOnly today, decimal? initialWeightKg, WeightUnit unit)
    {
        var validator = new Validator()
            .Required(input.Name, "Nome", Profile.NameMaxLength)
            .Must(input.BirthDate is null || (input.BirthDate >= new DateOnly(1900, 1, 1) && input.BirthDate <= today),
                "Informe uma data de nascimento válida.")
            .Must(input.HeightCm is null || input.HeightCm is >= 50 and <= 260, "A altura deve ficar entre 50 e 260 cm.")
            .Must(Enum.IsDefined(input.BiologicalSex), "Sexo biológico inválido.")
            .Must(Enum.IsDefined(input.Goal), "Objetivo inválido.")
            .Must(Enum.IsDefined(input.ExperienceLevel), "Nível de experiência inválido.")
            .Must(input.WeightUnit is null || Enum.IsDefined(input.WeightUnit.Value), "Unidade inválida.");
        BodyMeasurementService.ValidateWeight(validator, initialWeightKg, unit, required: false);
        validator.ThrowIfInvalid();
    }

    private static void Apply(Profile profile, ProfileInput input)
    {
        profile.BirthDate = input.BirthDate;
        profile.BiologicalSex = input.BiologicalSex;
        profile.HeightCm = input.HeightCm is { } h ? Math.Round(h, 1) : null;
        profile.Goal = input.Goal;
        profile.ExperienceLevel = input.ExperienceLevel;
    }

    /// <summary>Só o perfil ativo pode ser editado: para mudar outro perfil, entre nele (respeita o PIN de cada um).</summary>
    private async Task<Profile> GetEditableAsync(IUnitOfWork uow, Guid id, CancellationToken ct)
    {
        if (id != session.ProfileId)
            throw new DomainException("Entre no perfil para alterá-lo.");
        return await uow.Profiles.GetAsync(id, ct) ?? throw new NotFoundException("Perfil não encontrado.");
    }

    private void RequirePin(Profile profile, string? pin)
    {
        var check = session.VerifyPin(profile, pin);
        if (check.Success) return;
        throw new ValidationException([check.RetryAfter is { } wait
            ? $"Muitas tentativas. Tente de novo em {Labels.Duration((int)Math.Ceiling(wait.TotalSeconds))}."
            : "PIN incorreto."]);
    }

    /// <summary>Apaga os arquivos do usuário que nenhum perfil ou registro usa mais.</summary>
    private Task DeleteUnusedFilesAsync(IUnitOfWork uow, IEnumerable<string?> paths, CancellationToken ct) =>
        MediaCleanup.DeleteUnusedAsync(uow, mediaStorage, paths, ct);
}
