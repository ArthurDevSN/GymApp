namespace GymTrack.Domain.Enums;

/// <summary>Status de um programa de treinamento. Apenas um programa pode estar ativo.</summary>
public enum ProgramStatus
{
    Active = 1,
    Inactive = 2,
    Archived = 3
}

public enum TrainingGoal
{
    Hypertrophy = 1,
    Strength = 2,
    Cutting = 3,
    Bulking = 4,
    Endurance = 5,
    Maintenance = 6,
    Conditioning = 7,
    Other = 99
}

public enum EquipmentType
{
    Barbell = 1,
    Dumbbell = 2,
    Machine = 3,
    Cable = 4,
    Bodyweight = 5,
    SmithMachine = 6,
    Kettlebell = 7,
    EzBar = 8,
    ResistanceBand = 9,
    CardioMachine = 10,
    Other = 99
}

/// <summary>Define quais métricas fazem sentido para o exercício.</summary>
public enum ExerciseType
{
    /// <summary>Carga externa × repetições (ex.: supino).</summary>
    WeightReps = 1,
    /// <summary>Somente peso corporal; registra repetições (ex.: flexão).</summary>
    Bodyweight = 2,
    /// <summary>Peso corporal + carga adicional (ex.: barra fixa com lastro).</summary>
    WeightedBodyweight = 3,
    /// <summary>Peso corporal com assistência; a carga registrada é a assistência (menor = melhor).</summary>
    AssistedBodyweight = 4,
    /// <summary>Baseado em duração (ex.: prancha).</summary>
    Duration = 5,
    /// <summary>Cardio: duração e distância opcional.</summary>
    Cardio = 6
}

public enum SetType
{
    Warmup = 1,
    Preparatory = 2,
    Working = 3,
    DropSet = 4,
    BackOff = 5,
    Failure = 6
}

public enum SessionStatus
{
    InProgress = 1,
    Paused = 2,
    Completed = 3
}

public enum MediaType
{
    Image = 1,
    Gif = 2,
    Video = 3
}

public enum MediaSource
{
    Placeholder = 1,
    Bundled = 2,
    UserImported = 3
}

public enum RecordType
{
    MaxWeight = 1,
    MaxRepsAtWeight = 2,
    MaxSessionVolume = 3,
    MaxEstimatedOneRepMax = 4,
    MaxReps = 5,
    MaxDuration = 6,
    MaxDistance = 7
}

public enum WeightUnit
{
    Kg = 1,
    Lb = 2
}

public enum BiologicalSex
{
    NotInformed = 0,
    Female = 1,
    Male = 2
}

/// <summary>Objetivo corporal do perfil (diferente do objetivo de um programa de treino).</summary>
public enum BodyGoal
{
    NotInformed = 0,
    /// <summary>Emagrecimento.</summary>
    LoseFat = 1,
    /// <summary>Manutenção.</summary>
    Maintain = 2,
    /// <summary>Hipertrofia.</summary>
    GainMuscle = 3,
    /// <summary>Condicionamento físico.</summary>
    Performance = 4,
    /// <summary>Saúde e bem-estar (opção anterior ao GymTrack 2.0, mantida para os perfis que a escolheram).</summary>
    Health = 5,
    /// <summary>Ganho de peso.</summary>
    GainWeight = 6
}

/// <summary>Experiência com musculação informada pelo perfil (não altera regras de treino).</summary>
public enum ExperienceLevel
{
    NotInformed = 0,
    Beginner = 1,
    Intermediate = 2,
    Advanced = 3
}

/// <summary>
/// Origem de um registro de saúde (peso hoje; passos e atividades nas próximas etapas). Identifica dados importados
/// para nunca contar duas vezes a mesma medição vinda de fontes diferentes.
/// </summary>
public enum DataSource
{
    /// <summary>Digitado no GymTrack.</summary>
    Manual = 1,
    /// <summary>Importado de um arquivo.</summary>
    FileImport = 2,
    /// <summary>Health Connect (Android).</summary>
    HealthConnect = 3,
    /// <summary>HealthKit (iPhone).</summary>
    HealthKit = 4,
    /// <summary>Reservado: Samsung Health Data SDK, se um dia for usado (veja a análise da etapa 4).</summary>
    SamsungHealth = 5
}

public enum ThemePreference
{
    System = 0,
    Dark = 1,
    Light = 2
}

[Flags]
public enum WeekDays
{
    None = 0,
    Sunday = 1,
    Monday = 2,
    Tuesday = 4,
    Wednesday = 8,
    Thursday = 16,
    Friday = 32,
    Saturday = 64
}

public static class WeekDaysExtensions
{
    public static WeekDays ToFlag(this DayOfWeek day) => (WeekDays)(1 << (int)day);

    public static bool Includes(this WeekDays days, DayOfWeek day) => (days & day.ToFlag()) != 0;
}

/// <summary>Local de uma medida corporal (perímetro, em cm). Os valores são gravados no banco: não renumere.</summary>
public enum CircumferenceSite
{
    Waist = 1,
    Abdomen = 2,
    Chest = 3,
    Hips = 4,
    Neck = 5,
    LeftArm = 6,
    RightArm = 7,
    Forearm = 8,
    LeftThigh = 9,
    RightThigh = 10,
    LeftCalf = 11,
    RightCalf = 12
}

/// <summary>Ângulo de uma foto de evolução.</summary>
public enum PhotoCategory
{
    Front = 1,
    Side = 2,
    Back = 3
}

/// <summary>Métrica diária de atividade. Os valores são gravados no banco: não renumere.</summary>
public enum DailyMetric
{
    /// <summary>Passos no dia.</summary>
    Steps = 1,

    /// <summary>Distância percorrida no dia, em metros.</summary>
    Distance = 2,

    /// <summary>Energia ativa (gasto além do metabolismo de repouso) no dia, em kcal.</summary>
    ActiveEnergy = 3,

    /// <summary>Frequência cardíaca de repouso do dia, em bpm.</summary>
    RestingHeartRate = 4,

    /// <summary>Frequência cardíaca média do dia, em bpm.</summary>
    AverageHeartRate = 5
}

/// <summary>Tipo de uma atividade física fora do treino de musculação. Os valores são gravados no banco: não renumere.</summary>
public enum ActivityKind
{
    Walking = 1,
    Running = 2,
    Cycling = 3,
    Swimming = 4,
    Hiking = 5,
    StrengthTraining = 6,
    Yoga = 7,
    Pilates = 8,
    Dancing = 9,
    Elliptical = 10,
    Rowing = 11,
    StairClimbing = 12,
    Sports = 13,
    Hiit = 14,
    MartialArts = 15,
    Stretching = 16,
    Other = 99
}

/// <summary>Categorias de dados que uma plataforma de saúde pode entregar (uma ou mais permissões cada).</summary>
[Flags]
public enum HealthDataCategory
{
    None = 0,
    Steps = 1,
    Distance = 2,
    ActiveEnergy = 4,
    Exercise = 8,
    Weight = 16,
    BodyComposition = 32,
    HeartRate = 64
}

/// <summary>Como os dados de uma importação chegaram.</summary>
public enum ImportKind
{
    /// <summary>Atualização dos últimos dias de uma plataforma de saúde.</summary>
    Refresh = 1,

    /// <summary>Importação do histórico de uma plataforma de saúde.</summary>
    History = 2,

    /// <summary>Arquivo escolhido por quem usa o app.</summary>
    File = 3
}

public enum ImportStatus
{
    Succeeded = 1,

    /// <summary>Parte dos dados entrou; o restante falhou ou foi ignorado (veja a mensagem).</summary>
    Partial = 2,

    Failed = 3
}

/// <summary>Refeição do diário alimentar, na ordem do dia. Os valores são gravados no banco: não renumere.</summary>
public enum MealType
{
    Breakfast = 1,
    MorningSnack = 2,
    Lunch = 3,
    AfternoonSnack = 4,
    PreWorkout = 5,
    PostWorkout = 6,
    Dinner = 7,
    Supper = 8
}

/// <summary>Unidade da quantidade de um alimento. Os valores são gravados no banco: não renumere.</summary>
public enum FoodUnit
{
    Gram = 1,
    Milliliter = 2,

    /// <summary>Unidade ou porção contável (1 ovo, 1 fatia, 1 pote).</summary>
    Unit = 3
}

/// <summary>
/// Grupo de um alimento: os 15 grupos da Tabela Brasileira de Composição de Alimentos (TACO), mais suplementos e outros.
/// Os valores são gravados no banco: não renumere.
/// </summary>
public enum FoodCategory
{
    Cereals = 1,
    Vegetables = 2,
    Fruits = 3,
    FatsAndOils = 4,
    Seafood = 5,
    Meats = 6,
    Dairy = 7,
    Beverages = 8,
    Eggs = 9,
    Sugary = 10,
    Miscellaneous = 11,
    Industrialized = 12,
    PreparedFoods = 13,
    Legumes = 14,
    NutsAndSeeds = 15,
    Supplements = 16,
    Other = 99
}

/// <summary>
/// Nutriente acompanhado pelo diário. Micronutrientes entram como novos valores (com tabela própria), sem mudar os cinco
/// primeiros, que têm colunas fixas nos alimentos e nos registros.
/// </summary>
public enum Nutrient
{
    /// <summary>Energia, em kcal.</summary>
    Energy = 1,

    /// <summary>Proteínas, em g.</summary>
    Protein = 2,

    /// <summary>Carboidratos, em g.</summary>
    Carbohydrate = 3,

    /// <summary>Gorduras totais, em g.</summary>
    Fat = 4,

    /// <summary>Fibras alimentares, em g.</summary>
    Fiber = 5
}

/// <summary>
/// Tipo de um grupo de exercícios feitos em sequência, derivado da quantidade de exercícios e dos grupos musculares
/// principais (não é gravado: muda sozinho quando o grupo muda).
/// </summary>
public enum ExerciseGroupKind
{
    /// <summary>Dois exercícios do mesmo grupo muscular principal.</summary>
    BiSet = 1,

    /// <summary>Dois exercícios de grupos musculares diferentes.</summary>
    Superset = 2,

    /// <summary>Três exercícios do mesmo grupo muscular principal.</summary>
    TriSet = 3,

    /// <summary>Quatro ou mais exercícios do mesmo grupo muscular principal.</summary>
    GiantSet = 4,

    /// <summary>Três ou mais exercícios de grupos musculares diferentes.</summary>
    Circuit = 5
}

/// <summary>Fase de um ciclo de treinamento (periodização).</summary>
public enum CyclePhaseKind
{
    Adaptation = 1,
    Hypertrophy = 2,
    Strength = 3,
    Intensification = 4,
    Recovery = 5,
    Deload = 6
}

/// <summary>Tipo de lembrete local (todos opcionais e desligados até a pessoa ligar). Gravado no banco: não renumere.</summary>
public enum ReminderKind
{
    Workout = 1,
    Water = 2,
    Weight = 3,
    Meal = 4,
    WeeklySummary = 5
}

/// <summary>Período de um relatório.</summary>
public enum ReportPeriod
{
    Week = 1,
    Month = 2,
    Year = 3
}

/// <summary>Situação do vínculo de um perfil com a conta de sincronização. Gravado no banco: não renumere.</summary>
public enum SyncLinkStatus
{
    Active = 1,

    /// <summary>A conta não existe mais (excluída em outro aparelho ou pela página): a sincronização foi desligada aqui.</summary>
    AccountGone = 2
}

/// <summary>
/// Quem vale quando o mesmo documento existe neste aparelho e na conta, até a primeira leitura completa da conta.
/// Nada é apagado em nenhum dos casos: o que só existe de um lado passa para o outro. Gravado no banco: não renumere.
/// </summary>
public enum SyncJoinMode
{
    /// <summary>Vale o maior carimbo (o normal depois da primeira leitura).</summary>
    Merge = 0,

    /// <summary>"Baixar os dados da conta": vale o que está na conta (celular novo).</summary>
    KeepAccount = 1,

    /// <summary>"Enviar os dados deste aparelho": vale o que está aqui (por exemplo, depois de restaurar um backup).</summary>
    KeepDevice = 2
}

/// <summary>Por que a última sincronização não terminou. Gravado no banco: não renumere.</summary>
public enum SyncProblem
{
    None = 0,

    /// <summary>Sem conexão, ou a conexão caiu ou demorou demais.</summary>
    Offline = 1,

    /// <summary>O servidor está fora do ar ou com erro (5xx).</summary>
    ServerUnavailable = 2,

    /// <summary>Pedidos demais em pouco tempo (429).</summary>
    RateLimited = 3,

    /// <summary>O servidor recusou o pedido (versão do app ou do servidor incompatível).</summary>
    ServerRefused = 4,

    /// <summary>A chave da conta não está mais no armazenamento seguro deste aparelho.</summary>
    KeyMissing = 5,

    /// <summary>A cifra (AES-GCM) não existe neste aparelho.</summary>
    Unsupported = 6,

    /// <summary>Falha inesperada deste aparelho ao ler ou gravar os dados da sincronização.</summary>
    LocalError = 7
}
