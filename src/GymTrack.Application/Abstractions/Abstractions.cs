using GymTrack.Application.Models;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Abstractions;

public interface IClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
    DateOnly Today { get; }
}

/// <summary>Armazenamento local de mídias (imagens importadas e mídias empacotadas com o app).</summary>
public interface IMediaStorage
{
    string RootPath { get; }
    string GetFullPath(string relativePath);
    bool Exists(string relativePath);
    Task<string> SaveUserImageAsync(Stream content, string extension, CancellationToken ct = default);
    IReadOnlyList<string> ListUserFiles();
}

public interface IBackupService
{
    /// <summary>Gera um backup completo (.zip) na pasta informada e retorna o caminho do arquivo.</summary>
    Task<string> CreateBackupAsync(string outputDirectory, CancellationToken ct = default);

    /// <summary>Valida formato/versão do backup e retorna seus metadados. Lança <see cref="Common.BackupValidationException"/> se inválido.</summary>
    Task<BackupInfo> InspectAsync(string filePath, CancellationToken ct = default);

    /// <summary>Substitui todos os dados pelos do backup, de forma atômica (falha = nada é alterado).</summary>
    Task RestoreAsync(string filePath, CancellationToken ct = default);
}

public interface IUnitOfWorkFactory
{
    IUnitOfWork Create();
}

/// <summary>Unidade de trabalho de curta duração (um contexto de banco por caso de uso).</summary>
public interface IUnitOfWork : IAsyncDisposable
{
    IExerciseRepository Exercises { get; }
    IProgramRepository Programs { get; }
    ITemplateRepository Templates { get; }
    ISessionRepository Sessions { get; }
    IPersonalRecordRepository PersonalRecords { get; }
    ISettingsRepository Settings { get; }

    Task SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Executa o trabalho em uma transação; qualquer exceção desfaz todas as alterações.</summary>
    Task<T> InTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct = default);
}

public sealed record ExerciseFilter(
    string? Search = null,
    int? MuscleGroupId = null,
    EquipmentType? Equipment = null,
    bool FavoritesOnly = false,
    bool IncludeArchived = false,
    bool? CustomOnly = null);

public interface IExerciseRepository
{
    Task<Exercise?> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Exercise>> SearchAsync(ExerciseFilter filter, CancellationToken ct = default);
    Task<IReadOnlyList<Exercise>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default);
    Task<IReadOnlyList<Exercise>> GetBySeedKeysAsync(IEnumerable<string> keys, CancellationToken ct = default);
    Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default);
    Task<bool> IsReferencedAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<MuscleGroup>> GetMuscleGroupsAsync(CancellationToken ct = default);
    void Add(Exercise exercise);
    void Remove(Exercise exercise);
    void AddMedia(ExerciseMedia media);
}

public interface IProgramRepository
{
    Task<IReadOnlyList<TrainingProgram>> ListAsync(ProgramStatus? status, CancellationToken ct = default);
    Task<TrainingProgram?> GetAsync(Guid id, CancellationToken ct = default);
    Task<TrainingProgram?> GetActiveAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TrainingProgram>> GetSamplesAsync(CancellationToken ct = default);
    Task<Dictionary<Guid, (int Count, DateOnly? Last)>> GetSessionStatsAsync(CancellationToken ct = default);
    void Add(TrainingProgram program);
    void Remove(TrainingProgram program);
}

public interface ITemplateRepository
{
    Task<WorkoutTemplate?> GetAsync(Guid id, CancellationToken ct = default);
    Task<WorkoutTemplateVersion?> GetVersionAsync(Guid versionId, CancellationToken ct = default);
    Task<bool> IsVersionUsedAsync(Guid versionId, CancellationToken ct = default);
    Task<bool> IsTemplateUsedAsync(Guid templateId, CancellationToken ct = default);
    void Add(WorkoutTemplate template);
    void AddVersion(WorkoutTemplateVersion version);
    void AddExercise(WorkoutTemplateExercise exercise);
    void RemoveExercise(WorkoutTemplateExercise exercise);
    void Remove(WorkoutTemplate template);
}

public sealed record SessionFilter(
    DateOnly? From = null,
    DateOnly? To = null,
    Guid? ProgramId = null,
    Guid? TemplateId = null,
    Guid? ExerciseId = null,
    int? MuscleGroupId = null);

public sealed record SetRecordFilter(
    IReadOnlyCollection<Guid>? ExerciseIds = null,
    DateOnly? From = null,
    DateOnly? To = null);

public interface ISessionRepository
{
    Task<WorkoutSession?> GetAsync(Guid id, CancellationToken ct = default);
    Task<WorkoutSession?> GetActiveAsync(CancellationToken ct = default);
    Task<WorkoutSession?> GetBySetIdAsync(Guid setId, CancellationToken ct = default);
    Task<WorkoutSession?> GetBySessionExerciseIdAsync(Guid sessionExerciseId, CancellationToken ct = default);
    /// <summary>Sessões finalizadas com exercícios (sem séries), da mais recente para a mais antiga.</summary>
    Task<IReadOnlyList<WorkoutSession>> ListCompletedAsync(SessionFilter filter, CancellationToken ct = default);
    /// <summary>Sessões finalizadas com exercícios e séries (exportação).</summary>
    Task<IReadOnlyList<WorkoutSession>> ListCompletedWithSetsAsync(SessionFilter filter, CancellationToken ct = default);
    Task<IReadOnlyList<WorkoutSession>> GetSamplesAsync(CancellationToken ct = default);
    Task<WorkoutSession?> GetLastCompletedAsync(Guid? programId, CancellationToken ct = default);
    /// <summary>Última sessão finalizada da mesma ficha (mesma linhagem, ou mesmo nome quando sem ficha) antes de <paramref name="before"/>.</summary>
    Task<WorkoutSession?> GetPreviousSimilarAsync(Guid? lineageId, string name, DateTime before, Guid excludeSessionId, CancellationToken ct = default);
    Task<LastPerformance?> GetLastPerformanceAsync(Guid exerciseId, Guid? excludeSessionId, CancellationToken ct = default);
    Task<IReadOnlyList<SetRecord>> GetSetRecordsAsync(SetRecordFilter filter, CancellationToken ct = default);
    Task<IReadOnlyList<SessionDay>> GetSessionDaysAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default);
    Task<IReadOnlyList<ExerciseUsage>> GetExerciseUsageAsync(CancellationToken ct = default);
    void Add(WorkoutSession session);
    void Remove(WorkoutSession session);
    void AddExercise(WorkoutSessionExercise exercise);
    void RemoveExercise(WorkoutSessionExercise exercise);
    void AddSet(WorkoutSessionSet set);
    void RemoveSet(WorkoutSessionSet set);
}

public interface IPersonalRecordRepository
{
    Task<IReadOnlyList<PersonalRecord>> GetByExercisesAsync(IReadOnlyCollection<Guid> exerciseIds, CancellationToken ct = default);
    Task<IReadOnlyList<PersonalRecord>> GetRecentImprovementsAsync(DateOnly since, int take, CancellationToken ct = default);
    Task<IReadOnlyList<PersonalRecord>> GetBySessionAsync(Guid sessionId, CancellationToken ct = default);
    Task ReplaceForExercisesAsync(IReadOnlyCollection<Guid> exerciseIds, IEnumerable<PersonalRecord> records, CancellationToken ct = default);
    Task ReplaceAllAsync(IEnumerable<PersonalRecord> records, CancellationToken ct = default);
}

public interface ISettingsRepository
{
    Task<UserSettings> GetAsync(CancellationToken ct = default);
}
