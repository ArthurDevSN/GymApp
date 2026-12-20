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
    LoseFat = 1,
    Maintain = 2,
    GainMuscle = 3,
    Performance = 4,
    Health = 5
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
