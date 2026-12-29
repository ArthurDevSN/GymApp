using GymTrack.Application.Abstractions;
using GymTrack.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.Infrastructure.Persistence;

internal sealed class UnitOfWork : IUnitOfWork
{
    private readonly GymTrackDbContext _db;

    public UnitOfWork(GymTrackDbContext db)
    {
        _db = db;
        Profiles = new ProfileRepository(db);
        Exercises = new ExerciseRepository(db);
        Programs = new ProgramRepository(db);
        Templates = new TemplateRepository(db);
        Sessions = new SessionRepository(db);
        PersonalRecords = new PersonalRecordRepository(db);
        BodyMeasurements = new BodyMeasurementRepository(db);
        BodyCircumferences = new BodyCircumferenceRepository(db);
        ProgressPhotos = new ProgressPhotoRepository(db);
        DailyHealthValues = new DailyHealthValueRepository(db);
        ActivitySessions = new ActivitySessionRepository(db);
        ImportBatches = new ImportBatchRepository(db);
        HealthConnections = new HealthConnectionRepository(db);
        Foods = new FoodRepository(db);
        FoodEntries = new FoodEntryRepository(db);
        FavoriteMeals = new FavoriteMealRepository(db);
        WaterEntries = new WaterEntryRepository(db);
        TrainingCycles = new TrainingCycleRepository(db);
        Reminders = new ReminderRepository(db);
        Settings = new SettingsRepository(db);
        Sync = new SyncStateRepository(db);
    }

    public Guid? ProfileId => _db.ProfileId;
    public IProfileRepository Profiles { get; }
    public IExerciseRepository Exercises { get; }
    public IProgramRepository Programs { get; }
    public ITemplateRepository Templates { get; }
    public ISessionRepository Sessions { get; }
    public IPersonalRecordRepository PersonalRecords { get; }
    public IBodyMeasurementRepository BodyMeasurements { get; }
    public IBodyCircumferenceRepository BodyCircumferences { get; }
    public IProgressPhotoRepository ProgressPhotos { get; }
    public IDailyHealthValueRepository DailyHealthValues { get; }
    public IActivitySessionRepository ActivitySessions { get; }
    public IImportBatchRepository ImportBatches { get; }
    public IHealthConnectionRepository HealthConnections { get; }
    public IFoodRepository Foods { get; }
    public IFoodEntryRepository FoodEntries { get; }
    public IFavoriteMealRepository FavoriteMeals { get; }
    public IWaterEntryRepository WaterEntries { get; }
    public ITrainingCycleRepository TrainingCycles { get; }
    public IReminderRepository Reminders { get; }
    public ISettingsRepository Settings { get; }
    public ISyncStateRepository Sync { get; }

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);

    public async Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct = default)
    {
        if (_db.Database.CurrentTransaction is not null)
            return await work(ct);

        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            var result = await work(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    public ValueTask DisposeAsync() => _db.DisposeAsync();
}

/// <summary>
/// Abre cada unidade de trabalho já ligada ao perfil ativo naquele momento. Sem perfil ativo, o contexto
/// fica sem perfil: consultas pessoais voltam vazias e gravações pessoais falham (falha fechada).
/// </summary>
internal sealed class UnitOfWorkFactory(IDbContextFactory<GymTrackDbContext> factory, ICurrentProfile currentProfile) : IUnitOfWorkFactory
{
    public IUnitOfWork Create()
    {
        var db = factory.CreateDbContext();
        if (currentProfile.ProfileId is { } profileId) db.ForProfile(profileId);
        return new UnitOfWork(db);
    }

    public IUnitOfWork CreateForProfile(Guid profileId) => new UnitOfWork(factory.CreateDbContext().ForProfile(profileId));
}
