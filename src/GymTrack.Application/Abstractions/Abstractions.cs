using GymTrack.Application.Models;
using GymTrack.Application.Sync;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Abstractions;

public interface IClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
    DateOnly Today { get; }

    /// <summary>Converte um horário local (relógio do aparelho) em UTC, considerando o horário de verão daquela data.</summary>
    DateTime ToUtc(DateTime local);

    /// <summary>Converte um instante UTC no horário local do aparelho, considerando o horário de verão daquela data.</summary>
    DateTime ToLocal(DateTime utc);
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

/// <summary>
/// Documentos da sincronização de um perfil (docs/sincronizacao.md): lê os dados do perfil como documentos e aplica
/// documentos recebidos de outro aparelho, com as regras de junção. Não usa rede nem guarda estado da sincronização.
/// </summary>
public interface ISyncDocumentStore
{
    /// <summary>Todos os documentos que o perfil sincroniza, tipo a tipo, na ordem de aplicação.</summary>
    IAsyncEnumerable<SyncDocument> ExportAsync(Guid profileId, CancellationToken ct = default);

    /// <summary>
    /// Aplica documentos que venceram a comparação de carimbos (as inclusões e alterações primeiro, na ordem de
    /// dependência; depois as exclusões, na ordem inversa). Cada documento é aplicado por inteiro ou não é aplicado;
    /// um documento recusado não impede os outros. Recalcula os recordes dos exercícios afetados.
    /// </summary>
    Task<SyncApplyReport> ApplyAsync(Guid profileId, IReadOnlyList<SyncIncoming> documents, CancellationToken ct = default);
}

/// <summary>
/// Cliente HTTP do servidor da sincronização (contrato em <see cref="SyncApi"/>). Só envia identificadores
/// derivados da chave e envelopes cifrados. Falhas viram <see cref="SyncApiException"/>, com o motivo para o motor
/// decidir (tentar de novo mais tarde, entrar de novo com a chave ou desligar a sincronização).
/// </summary>
public interface ISyncApiClient
{
    /// <summary>Cria a conta com o primeiro aparelho (201). Conta que já existe: <see cref="SyncApiFailure.AccountExists"/>.</summary>
    Task<SyncSessionResponse> CreateAccountAsync(SyncCredentialsRequest request, CancellationToken ct = default);

    /// <summary>Entra na conta e registra este aparelho. Chave sem conta: <see cref="SyncApiFailure.InvalidCredentials"/>.</summary>
    Task<SyncSessionResponse> SignInAsync(SyncCredentialsRequest request, CancellationToken ct = default);

    /// <summary>Exclui a conta e tudo o que ela guarda.</summary>
    Task DeleteAccountAsync(SyncCredentialsRequest request, CancellationToken ct = default);

    Task<SyncAccountInfo> GetAccountAsync(string token, CancellationToken ct = default);

    Task DisconnectDeviceAsync(string token, Guid deviceId, CancellationToken ct = default);

    Task<SyncPullResponse> PullAsync(string token, long since, int limit, CancellationToken ct = default);

    Task<SyncPushResponse> PushAsync(string token, SyncPushRequest request, CancellationToken ct = default);
}

/// <summary>
/// Armazenamento seguro do sistema (Android: Keystore; iOS: Keychain), implementado pelo app com o SecureStorage do
/// MAUI, que existe nos dois sistemas. Guarda só a chave da conta e o token de cada vínculo (<see cref="SyncSecrets"/>).
/// </summary>
public interface ISecureStore
{
    Task<string?> GetAsync(string key);

    Task SetAsync(string key, string value);

    Task RemoveAsync(string key);
}

/// <summary>
/// Estado da sincronização do perfil da unidade de trabalho: vínculo, estado de cada documento e pendências. É estado do
/// aparelho (fora do backup) e nunca guarda a chave da conta ou o token.
/// </summary>
public interface ISyncStateRepository
{
    /// <summary>Vínculo do perfil (rastreado), ou nulo se a sincronização nunca foi ligada.</summary>
    Task<SyncLink?> GetLinkAsync(CancellationToken ct = default);

    void AddLink(SyncLink link);

    /// <summary>Desliga a sincronização do perfil: apaga o vínculo, o estado dos documentos e as pendências.</summary>
    Task ClearAsync(CancellationToken ct = default);

    /// <summary>Esquece o estado dos documentos e os recebidos pendentes; o vínculo fica.</summary>
    Task ForgetDocumentsAsync(CancellationToken ct = default);

    /// <summary>
    /// Outro perfil deste aparelho que já sincroniza com a conta. Exceção documentada na invariante 6 do CLAUDE.md: lê os
    /// vínculos de todos os perfis só para impedir que dois perfis do mesmo aparelho usem a mesma conta.
    /// </summary>
    Task<Guid?> FindProfileUsingAccountAsync(string accountId, CancellationToken ct = default);

    /// <summary>Estado de todos os documentos do perfil (rastreados).</summary>
    Task<List<SyncDocState>> ListStatesAsync(CancellationToken ct = default);

    void AddState(SyncDocState state);

    void RemoveState(SyncDocState state);

    /// <summary>Documentos recebidos e ainda não aplicados (rastreados).</summary>
    Task<List<SyncPendingDocument>> ListPendingAsync(CancellationToken ct = default);

    void AddPending(SyncPendingDocument document);

    void RemovePending(SyncPendingDocument document);

    /// <summary>Alterações locais esperando envio, documentos esperando outro e documentos recusados.</summary>
    Task<(int Outgoing, int Waiting, int Rejected)> CountAsync(CancellationToken ct = default);
}

/// <summary>
/// Gera o PDF de um relatório no próprio aparelho, sem serviços externos, a partir do mesmo conteúdo da tela
/// (<see cref="Text.ReportText.Document"/>).
/// </summary>
public interface IReportPdfRenderer
{
    /// <summary>O arquivo PDF (montado fora da thread da interface).</summary>
    Task<byte[]> RenderAsync(Models.ReportDocument document, CancellationToken ct = default);
}

/// <summary>
/// Perfil ativo do app. Cada unidade de trabalho captura o perfil no momento em que é aberta
/// (uma unidade aberta antes de uma troca termina no perfil antigo).
/// </summary>
public interface ICurrentProfile
{
    /// <summary>Perfil ativo; nulo antes de escolher ou criar um perfil (dados pessoais invisíveis, gravações recusadas).</summary>
    Guid? ProfileId { get; }

    /// <summary>Disparado após a troca de perfil. Pode ocorrer em uma thread de segundo plano.</summary>
    event EventHandler? Changed;
}

public interface IUnitOfWorkFactory
{
    /// <summary>Unidade de trabalho do perfil ativo.</summary>
    IUnitOfWork Create();

    /// <summary>Unidade de trabalho de um perfil específico (criação de perfil, dados de exemplo, recálculos após restaurar).</summary>
    IUnitOfWork CreateForProfile(Guid profileId);
}

/// <summary>Unidade de trabalho de curta duração (um contexto de banco por caso de uso).</summary>
public interface IUnitOfWork : IAsyncDisposable
{
    /// <summary>Perfil desta unidade de trabalho: só os dados dele são lidos e gravados.</summary>
    Guid? ProfileId { get; }

    IProfileRepository Profiles { get; }
    IExerciseRepository Exercises { get; }
    IProgramRepository Programs { get; }
    ITemplateRepository Templates { get; }
    ISessionRepository Sessions { get; }
    IPersonalRecordRepository PersonalRecords { get; }
    IBodyMeasurementRepository BodyMeasurements { get; }
    IBodyCircumferenceRepository BodyCircumferences { get; }
    IProgressPhotoRepository ProgressPhotos { get; }
    IDailyHealthValueRepository DailyHealthValues { get; }
    IActivitySessionRepository ActivitySessions { get; }
    IImportBatchRepository ImportBatches { get; }
    IHealthConnectionRepository HealthConnections { get; }
    IFoodRepository Foods { get; }
    IFoodEntryRepository FoodEntries { get; }
    IFavoriteMealRepository FavoriteMeals { get; }
    IWaterEntryRepository WaterEntries { get; }
    ITrainingCycleRepository TrainingCycles { get; }
    IReminderRepository Reminders { get; }
    ISettingsRepository Settings { get; }
    ISyncStateRepository Sync { get; }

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
    /// <summary>Nome em uso entre os exercícios visíveis ao perfil (biblioteca e personalizados dele), exceto os arquivados.</summary>
    Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default);

    /// <summary>Usado em alguma ficha ou sessão de qualquer perfil.</summary>
    Task<bool> IsReferencedAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<MuscleGroup>> GetMuscleGroupsAsync(CancellationToken ct = default);
    /// <summary>Grupos secundários do cadastro atual de cada exercício (as sessões guardam só o primário).</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<int>>> GetSecondaryMusclesAsync(IEnumerable<Guid> exerciseIds, CancellationToken ct = default);
    void Add(Exercise exercise);
    void Remove(Exercise exercise);
    void AddMedia(ExerciseMedia media);
    void AddState(ProfileExerciseState state);
}

/// <summary>Perfis do aparelho (a tabela não é filtrada: todos os perfis são listados).</summary>
public interface IProfileRepository
{
    Task<IReadOnlyList<Profile>> ListAsync(CancellationToken ct = default);
    Task<Profile?> GetAsync(Guid id, CancellationToken ct = default);
    Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default);
    Task<ProfileDataCounts> CountDataAsync(Guid profileId, CancellationToken ct = default);
    void Add(Profile profile);
    void AddSettings(ProfileSettings settings);

    /// <summary>
    /// Apaga o perfil e todas as linhas dele, em todas as tabelas. Devolve as mídias do usuário que ele
    /// referenciava (fotos e imagens importadas) para que os arquivos sem outro uso sejam apagados.
    /// </summary>
    Task<IReadOnlyList<string>> DeleteWithAllDataAsync(Guid profileId, CancellationToken ct = default);

    /// <summary>Indica se algum perfil ou registro ainda usa o arquivo de mídia.</summary>
    Task<bool> IsMediaReferencedAsync(string relativePath, CancellationToken ct = default);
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

    /// <summary>
    /// A versão já está na conta de sincronização (enviada ou recebida): conta como usada para o versionamento, porque
    /// outro aparelho pode ter treinado com ela (docs/sincronizacao.md).
    /// </summary>
    Task<bool> IsVersionSyncedAsync(Guid versionId, CancellationToken ct = default);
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
    /// <summary>Últimas sessões finalizadas com o exercício (a mais recente primeiro), com as séries concluídas, RPE e RIR.</summary>
    Task<IReadOnlyList<LastPerformance>> GetRecentPerformancesAsync(Guid exerciseId, Guid? excludeSessionId, int count, CancellationToken ct = default);
    Task<IReadOnlyList<SetRecord>> GetSetRecordsAsync(SetRecordFilter filter, CancellationToken ct = default);
    Task<IReadOnlyList<SessionDay>> GetSessionDaysAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default);
    Task<IReadOnlyList<ExerciseUsage>> GetExerciseUsageAsync(CancellationToken ct = default);
    /// <summary>Quantas vezes cada exercício já foi usado no lugar de <paramref name="replacedExerciseId"/> (substituições em sessões).</summary>
    Task<IReadOnlyDictionary<Guid, int>> GetSubstitutionCountsAsync(Guid replacedExerciseId, CancellationToken ct = default);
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

/// <summary>Peso e gordura corporal do perfil (do mais antigo para o mais recente, salvo indicação).</summary>
public interface IBodyMeasurementRepository
{
    Task<BodyMeasurement?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Medições entre as datas (inclusivas; nulas = sem limite), em ordem cronológica.</summary>
    Task<IReadOnlyList<BodyMeasurement>> ListAsync(DateOnly? from, DateOnly? to, CancellationToken ct = default);

    /// <summary>As medições mais recentes, da mais nova para a mais antiga.</summary>
    Task<IReadOnlyList<BodyMeasurement>> ListRecentAsync(int take, CancellationToken ct = default);

    /// <summary>Medição mais recente com peso (ou com gordura, se <paramref name="bodyFat"/>).</summary>
    Task<BodyMeasurement?> GetLatestAsync(bool bodyFat, CancellationToken ct = default);

    /// <summary>Primeira medição com peso (ou com gordura, se <paramref name="bodyFat"/>): o peso inicial do perfil.</summary>
    Task<BodyMeasurement?> GetEarliestAsync(bool bodyFat, CancellationToken ct = default);

    Task<int> CountAsync(CancellationToken ct = default);
    Task<IReadOnlyList<BodyMeasurement>> GetSamplesAsync(CancellationToken ct = default);

    /// <summary>Medições de uma fonte entre as datas, rastreadas (para atualizar ou remover numa importação).</summary>
    Task<IReadOnlyList<BodyMeasurement>> ListTrackedAsync(DataSource source, DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Quantidade de medições do perfil vindas da fonte.</summary>
    Task<int> CountSourceAsync(DataSource source, CancellationToken ct = default);

    /// <summary>Apaga todas as medições do perfil vindas da fonte. Devolve quantas saíram.</summary>
    Task<int> DeleteSourceAsync(DataSource source, CancellationToken ct = default);

    void Add(BodyMeasurement measurement);
    void Remove(BodyMeasurement measurement);
}

public interface IBodyCircumferenceRepository
{
    /// <summary>Todas as medidas do perfil, por dia e local, em ordem cronológica.</summary>
    Task<IReadOnlyList<BodyCircumference>> ListAsync(CancellationToken ct = default);

    /// <summary>Medidas de um dia, rastreadas (para corrigir ou excluir).</summary>
    Task<IReadOnlyList<BodyCircumference>> ListDayAsync(DateOnly day, CancellationToken ct = default);

    /// <summary>Quantidade de dias com alguma medida.</summary>
    Task<int> CountDaysAsync(CancellationToken ct = default);

    void Add(BodyCircumference value);
    void Remove(BodyCircumference value);
}

public interface IProgressPhotoRepository
{
    Task<ProgressPhoto?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Fotos do perfil (de um ângulo ou de todos), da mais recente para a mais antiga.</summary>
    Task<IReadOnlyList<ProgressPhoto>> ListAsync(PhotoCategory? category, CancellationToken ct = default);

    Task<int> CountAsync(CancellationToken ct = default);
    void Add(ProgressPhoto photo);
    void Remove(ProgressPhoto photo);
}

public interface IDailyHealthValueRepository
{
    /// <summary>Valores de todas as fontes entre as datas (inclusivas), sem rastreamento.</summary>
    Task<IReadOnlyList<DailyHealthValue>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Valores de uma fonte entre as datas, rastreados (para atualizar ou remover).</summary>
    Task<IReadOnlyList<DailyHealthValue>> ListTrackedAsync(DataSource source, DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Primeiro dia com algum valor.</summary>
    Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default);

    /// <summary>Quantidade de dias com algum valor.</summary>
    Task<int> CountDaysAsync(CancellationToken ct = default);

    Task<IReadOnlyList<DailyHealthValue>> GetSamplesAsync(CancellationToken ct = default);

    void Add(DailyHealthValue value);
    void Remove(DailyHealthValue value);

    /// <summary>Quantidade de dias com algum valor vindo da fonte.</summary>
    Task<int> CountSourceDaysAsync(DataSource source, CancellationToken ct = default);

    /// <summary>Apaga todos os valores do perfil vindos da fonte. Devolve quantos saíram.</summary>
    Task<int> DeleteSourceAsync(DataSource source, CancellationToken ct = default);
}

public interface IActivitySessionRepository
{
    Task<ActivitySession?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Atividades com início entre as datas (inclusivas), da mais recente para a mais antiga.</summary>
    Task<IReadOnlyList<ActivitySession>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>As atividades mais recentes, da mais nova para a mais antiga.</summary>
    Task<IReadOnlyList<ActivitySession>> ListRecentAsync(int take, CancellationToken ct = default);

    /// <summary>Atividades de uma fonte com início entre as datas, rastreadas (para atualizar ou remover).</summary>
    Task<IReadOnlyList<ActivitySession>> ListTrackedAsync(DataSource source, DateOnly from, DateOnly to, CancellationToken ct = default);

    Task<int> CountAsync(CancellationToken ct = default);
    Task<int> CountSourceAsync(DataSource source, CancellationToken ct = default);
    Task<IReadOnlyList<ActivitySession>> GetSamplesAsync(CancellationToken ct = default);
    void Add(ActivitySession session);
    void Remove(ActivitySession session);

    /// <summary>Apaga todas as atividades do perfil vindas da fonte. Devolve quantas saíram.</summary>
    Task<int> DeleteSourceAsync(DataSource source, CancellationToken ct = default);
}

public interface IImportBatchRepository
{
    /// <summary>Importações mais recentes (de uma fonte ou de todas), da mais nova para a mais antiga.</summary>
    Task<IReadOnlyList<ImportBatch>> ListRecentAsync(int take, DataSource? source = null, CancellationToken ct = default);

    void Add(ImportBatch batch);

    /// <summary>Mantém só os <paramref name="keep"/> registros mais recentes do perfil.</summary>
    Task PruneAsync(int keep, CancellationToken ct = default);
}

public interface IHealthConnectionRepository
{
    /// <summary>Ligação do perfil com a plataforma (rastreada), em qualquer aparelho.</summary>
    Task<HealthConnection?> GetAsync(DataSource provider, CancellationToken ct = default);

    /// <summary>
    /// Perfil (de qualquer um) ligado à plataforma nesta instalação do app. Verificação entre perfis: devolve só o
    /// identificador, para que dois perfis não importem os dados de saúde do mesmo aparelho.
    /// </summary>
    Task<Guid?> FindProfileOnDeviceAsync(DataSource provider, string deviceInstallationId, CancellationToken ct = default);

    void Add(HealthConnection connection);
    void Remove(HealthConnection connection);
}

public sealed record FoodFilter(
    string? Search = null,
    FoodCategory? Category = null,
    bool FavoritesOnly = false,
    bool IncludeArchived = false,
    bool? CustomOnly = null);

public interface IFoodRepository
{
    /// <summary>Alimento visível ao perfil (biblioteca ou personalizado dele), rastreado.</summary>
    Task<Food?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Busca sem acentos e sem diferenciar maiúsculas; favoritos primeiro, depois por nome.</summary>
    Task<IReadOnlyList<Food>> SearchAsync(FoodFilter filter, CancellationToken ct = default);

    /// <summary>Alimentos visíveis ao perfil com estes identificadores, sem rastreamento.</summary>
    Task<IReadOnlyList<Food>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default);

    /// <summary>Nome em uso entre os alimentos personalizados do perfil, exceto os arquivados.</summary>
    Task<bool> CustomNameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default);

    /// <summary>Usado no diário ou numa refeição favorita de qualquer perfil (só devolve sim/não).</summary>
    Task<bool> IsReferencedAsync(Guid id, CancellationToken ct = default);

    /// <summary>Alimentos registrados por último no diário (identificadores, do mais recente ao mais antigo).</summary>
    Task<IReadOnlyList<Guid>> GetRecentIdsAsync(int take, CancellationToken ct = default);

    Task<int> CountCustomAsync(CancellationToken ct = default);
    void Add(Food food);
    void Remove(Food food);
    void AddState(ProfileFoodState state);
    void RemoveState(ProfileFoodState state);
}

public interface IFoodEntryRepository
{
    /// <summary>Registro do perfil, rastreado.</summary>
    Task<FoodEntry?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Registros entre as datas (inclusivas), sem rastreamento, por data, refeição e ordem.</summary>
    Task<IReadOnlyList<FoodEntry>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Registros de uma refeição de um dia, rastreados, na ordem.</summary>
    Task<IReadOnlyList<FoodEntry>> ListMealAsync(DateOnly date, MealType meal, CancellationToken ct = default);

    /// <summary>Maior ordem usada numa refeição de um dia (−1 se vazia).</summary>
    Task<int> GetLastSortOrderAsync(DateOnly date, MealType meal, CancellationToken ct = default);

    /// <summary>Registros de uma refeição de um dia.</summary>
    Task<int> CountMealAsync(DateOnly date, MealType meal, CancellationToken ct = default);

    /// <summary>Registros do perfil feitos com um alimento.</summary>
    Task<int> CountByFoodAsync(Guid foodId, CancellationToken ct = default);

    /// <summary>Registros do perfil feitos com um alimento, rastreados (para corrigir os valores copiados).</summary>
    Task<IReadOnlyList<FoodEntry>> ListByFoodTrackedAsync(Guid foodId, CancellationToken ct = default);

    /// <summary>Primeiro dia com algum registro.</summary>
    Task<DateOnly?> GetFirstDateAsync(CancellationToken ct = default);

    /// <summary>Quantidade de dias com algum registro.</summary>
    Task<int> CountDaysAsync(CancellationToken ct = default);

    void Add(FoodEntry entry);
    void Remove(FoodEntry entry);
}

public interface IFavoriteMealRepository
{
    /// <summary>Refeições favoritas do perfil com itens e alimentos, sem rastreamento, por nome.</summary>
    Task<IReadOnlyList<FavoriteMeal>> ListAsync(CancellationToken ct = default);

    /// <summary>Refeição favorita com itens e alimentos, rastreada.</summary>
    Task<FavoriteMeal?> GetAsync(Guid id, CancellationToken ct = default);

    Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct = default);

    /// <summary>Alguma refeição favorita do perfil usa o alimento.</summary>
    Task<bool> UsesFoodAsync(Guid foodId, CancellationToken ct = default);

    void Add(FavoriteMeal meal);
    void Remove(FavoriteMeal meal);
}

public interface ITrainingCycleRepository
{
    /// <summary>Ciclo do perfil com as fases, rastreado.</summary>
    Task<TrainingCycle?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Todos os ciclos do perfil com as fases, sem rastreamento, do início mais recente para o mais antigo.</summary>
    Task<IReadOnlyList<TrainingCycle>> ListAsync(CancellationToken ct = default);

    Task<IReadOnlyList<TrainingCycle>> GetSamplesAsync(CancellationToken ct = default);
    void Add(TrainingCycle cycle);
    void Remove(TrainingCycle cycle);
    void AddPhase(TrainingCyclePhase phase);
    void RemovePhase(TrainingCyclePhase phase);
}

public interface IReminderRepository
{
    /// <summary>Lembretes do perfil (ligados ou não), rastreados.</summary>
    Task<IReadOnlyList<Reminder>> ListAsync(CancellationToken ct = default);

    void Add(Reminder reminder);
}

public interface IWaterEntryRepository
{
    /// <summary>Registro do perfil, rastreado.</summary>
    Task<WaterEntry?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Registros entre as datas (inclusivas), sem rastreamento, por horário.</summary>
    Task<IReadOnlyList<WaterEntry>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>Quantidade de dias com algum registro.</summary>
    Task<int> CountDaysAsync(CancellationToken ct = default);

    Task<IReadOnlyList<WaterEntry>> GetSamplesAsync(CancellationToken ct = default);
    void Add(WaterEntry entry);
    void Remove(WaterEntry entry);
}

public interface ISettingsRepository
{
    /// <summary>Preferências do perfil desta unidade de trabalho (criadas com os padrões se ainda não existirem).</summary>
    Task<ProfileSettings> GetAsync(CancellationToken ct = default);

    /// <summary>Estado do aparelho (linha única): biblioteca, último backup e perfil ativo.</summary>
    Task<DeviceSettings> GetDeviceAsync(CancellationToken ct = default);
}

/// <summary>Identificador desta instalação do app: gerado no primeiro uso, guardado no aparelho e perdido ao desinstalar.</summary>
public interface IAppInstallation
{
    string InstallationId { get; }
}

/// <summary>Por que uma leitura da plataforma de saúde falhou.</summary>
public enum HealthReadError
{
    Failed = 0,

    /// <summary>Permissão retirada ou não concedida.</summary>
    PermissionDenied = 1,

    /// <summary>Limite de leituras da plataforma atingido: tente mais tarde.</summary>
    RateLimited = 2,

    /// <summary>Plataforma indisponível no momento (atualização, sincronização em andamento).</summary>
    Unavailable = 3
}

/// <summary>Falha de leitura da plataforma de saúde; a mensagem é exibida ao usuário.</summary>
public sealed class HealthDataException(HealthReadError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public HealthReadError Error { get; } = error;
}

/// <summary>
/// Plataforma de saúde do aparelho (Health Connect, HealthKit). Só leitura: o GymTrack não grava na plataforma.
/// As implementações ficam no projeto de cada sistema; sem plataforma, <see cref="UnavailableHealthDataProvider"/>.
/// As leituras podem ser chamadas fora da thread da interface; o pedido de permissões, só nela.
/// </summary>
public interface IHealthDataProvider
{
    DataSource Source { get; }

    /// <summary>Nome exibido ("Health Connect").</summary>
    string Name { get; }

    HealthDataCategory SupportedCategories { get; }

    /// <summary>A plataforma tem permissão própria para ler mais de 30 dias antes da primeira permissão.</summary>
    bool SupportsHistoryAccess { get; }

    HealthPlatformStatus GetStatus();

    /// <summary>Categorias com todas as permissões de leitura concedidas.</summary>
    Task<HealthDataCategory> GetGrantedAsync(CancellationToken ct = default);

    Task<bool> HasHistoryAccessAsync(CancellationToken ct = default);

    /// <summary>
    /// Pede ao sistema as permissões das categorias (e, com <paramref name="history"/>, a do histórico).
    /// Chame na thread da interface, a partir de um toque. Devolve as categorias concedidas.
    /// </summary>
    Task<HealthDataCategory> RequestAccessAsync(HealthDataCategory categories, bool history);

    /// <summary>Totais diários (dias locais, inclusivos) das métricas das categorias pedidas.</summary>
    Task<IReadOnlyList<HealthDailyTotal>> ReadDailyTotalsAsync(DateOnly from, DateOnly to, HealthDataCategory categories, CancellationToken ct = default);

    /// <summary>
    /// Sessões de exercício iniciadas entre as datas; distância e energia de cada sessão quando
    /// <paramref name="metrics"/> inclui as categorias correspondentes.
    /// </summary>
    Task<IReadOnlyList<HealthExerciseRecord>> ReadExercisesAsync(DateOnly from, DateOnly to, HealthDataCategory metrics, CancellationToken ct = default);

    /// <summary>Peso (<see cref="HealthDataCategory.Weight"/>), gordura e massa magra (<see cref="HealthDataCategory.BodyComposition"/>).</summary>
    Task<IReadOnlyList<HealthBodyRecord>> ReadBodyAsync(DateOnly from, DateOnly to, HealthDataCategory categories, CancellationToken ct = default);

    /// <summary>Abre a tela do sistema para ver ou retirar as permissões do app.</summary>
    Task<bool> OpenPermissionSettingsAsync();
}

/// <summary>Plataforma de saúde ausente neste sistema; o motivo exibido vem do projeto de cada sistema.</summary>
public sealed class UnavailableHealthDataProvider(DataSource source, string name, string reason) : IHealthDataProvider
{
    public DataSource Source => source;
    public string Name => name;
    public HealthDataCategory SupportedCategories => HealthDataCategory.None;
    public bool SupportsHistoryAccess => false;
    public HealthPlatformStatus GetStatus() => new(false, reason);
    public Task<HealthDataCategory> GetGrantedAsync(CancellationToken ct = default) => Task.FromResult(HealthDataCategory.None);
    public Task<bool> HasHistoryAccessAsync(CancellationToken ct = default) => Task.FromResult(false);
    public Task<HealthDataCategory> RequestAccessAsync(HealthDataCategory categories, bool history) => Task.FromResult(HealthDataCategory.None);
    public Task<IReadOnlyList<HealthDailyTotal>> ReadDailyTotalsAsync(DateOnly from, DateOnly to, HealthDataCategory categories, CancellationToken ct = default) =>
        throw new HealthDataException(HealthReadError.Unavailable, reason);
    public Task<IReadOnlyList<HealthExerciseRecord>> ReadExercisesAsync(DateOnly from, DateOnly to, HealthDataCategory metrics, CancellationToken ct = default) =>
        throw new HealthDataException(HealthReadError.Unavailable, reason);
    public Task<IReadOnlyList<HealthBodyRecord>> ReadBodyAsync(DateOnly from, DateOnly to, HealthDataCategory categories, CancellationToken ct = default) =>
        throw new HealthDataException(HealthReadError.Unavailable, reason);
    public Task<bool> OpenPermissionSettingsAsync() => Task.FromResult(false);
}
