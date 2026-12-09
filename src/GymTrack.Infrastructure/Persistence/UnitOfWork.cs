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
        Exercises = new ExerciseRepository(db);
        Programs = new ProgramRepository(db);
        Templates = new TemplateRepository(db);
        Sessions = new SessionRepository(db);
        PersonalRecords = new PersonalRecordRepository(db);
        Settings = new SettingsRepository(db);
    }

    public IExerciseRepository Exercises { get; }
    public IProgramRepository Programs { get; }
    public ITemplateRepository Templates { get; }
    public ISessionRepository Sessions { get; }
    public IPersonalRecordRepository PersonalRecords { get; }
    public ISettingsRepository Settings { get; }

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

internal sealed class UnitOfWorkFactory(IDbContextFactory<GymTrackDbContext> factory) : IUnitOfWorkFactory
{
    public IUnitOfWork Create() => new UnitOfWork(factory.CreateDbContext());
}
