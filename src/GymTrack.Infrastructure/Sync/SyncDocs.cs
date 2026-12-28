using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using GymTrack.Domain.Enums;

namespace GymTrack.Infrastructure.Sync;

// Conteúdo dos documentos da sincronização (docs/sincronizacao.md). Cada tipo leva só os campos que sincronizam:
// nada do aparelho (PIN, foto, tema, imagem escolhida), nada derivado (recordes) e nenhum id de perfil (cada aparelho
// grava o próprio). Exercícios e alimentos são referenciados por SyncItemRef ("lib:chave" ou "own:id").
// Mudou um campo? É outro formato: um app mais antigo recusa campos que não conhece (JsonUnmappedMemberHandling.Disallow)
// em vez de descartá-los e devolver o documento sem eles.

internal sealed record ProfileDoc
{
    public string Name { get; init; } = "";
    public DateOnly? BirthDate { get; init; }
    public BiologicalSex BiologicalSex { get; init; }
    public decimal? HeightCm { get; init; }
    public BodyGoal Goal { get; init; }
    public ExperienceLevel ExperienceLevel { get; init; }
    public DateTime CreatedAt { get; init; }
}

internal sealed record SettingsDoc
{
    public WeightUnit WeightUnit { get; init; }
    public int DefaultRestSeconds { get; init; }
    public bool AutoStartRestTimer { get; init; }
    public bool ShowRpe { get; init; }
    public bool ShowRir { get; init; }
    public decimal WeightIncrementKg { get; init; }
    public DayOfWeek FirstDayOfWeek { get; init; }
    public int? DailyStepGoal { get; init; }
    public int? DailyCalorieGoalKcal { get; init; }
    public int? DailyProteinGoalG { get; init; }
    public int? DailyCarbsGoalG { get; init; }
    public int? DailyFatGoalG { get; init; }
    public int? DailyFiberGoalG { get; init; }
    public int? DailyWaterGoalMl { get; init; }
    public decimal? BarWeightKg { get; init; }
    public string? AvailablePlatesKg { get; init; }
    public string? WarmupScheme { get; init; }
    public int? WarmupRestSeconds { get; init; }
    public string? DashboardCards { get; init; }
    public string? DashboardIndicators { get; init; }
}

internal sealed record ExerciseDoc
{
    public string Name { get; init; } = "";
    public string? NameEn { get; init; }
    public int PrimaryMuscleGroupId { get; init; }
    public List<int> SecondaryMuscleGroupIds { get; init; } = [];
    public EquipmentType Equipment { get; init; }
    public ExerciseType Type { get; init; }
    public bool IsUnilateral { get; init; }
    public string? Description { get; init; }
    public string? Instructions { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record ExerciseStateDoc
{
    public bool IsFavorite { get; init; }
    public string? Notes { get; init; }
    public int? DefaultRestSeconds { get; init; }
    public bool IsArchived { get; init; }
}

internal sealed record FoodDoc
{
    public string Name { get; init; } = "";
    public FoodCategory Category { get; init; }
    public string? Description { get; init; }
    public FoodUnit Unit { get; init; }
    public decimal ReferenceAmount { get; init; }
    public decimal EnergyKcal { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public decimal? FiberG { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record FoodStateDoc
{
    public bool IsFavorite { get; init; }
    public bool IsArchived { get; init; }
}

internal sealed record ProgramDoc
{
    public string Name { get; init; } = "";
    public string? Description { get; init; }
    public TrainingGoal Goal { get; init; }
    public DateOnly? StartDate { get; init; }
    public DateOnly? EndDate { get; init; }
    public string? Notes { get; init; }
    public ProgramStatus Status { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public DateTime? ArchivedAt { get; init; }
}

internal sealed record TemplateDoc
{
    public Guid ProgramId { get; init; }
    public string Name { get; init; } = "";
    public string? Notes { get; init; }
    public int SortOrder { get; init; }
    public WeekDays ScheduledDays { get; init; }
    public Guid LineageId { get; init; }
    public bool IsArchived { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record TemplateVersionDoc
{
    public Guid TemplateId { get; init; }
    public int VersionNumber { get; init; }
    public string? ChangeNote { get; init; }
    public DateTime CreatedAt { get; init; }
    public List<TemplateExerciseDoc> Exercises { get; init; } = [];
}

internal sealed record TemplateExerciseDoc
{
    public Guid Id { get; init; }
    public string Exercise { get; init; } = "";
    public int SortOrder { get; init; }
    public int PlannedSets { get; init; }
    public int WarmupSets { get; init; }
    public int? RepsMin { get; init; }
    public int? RepsMax { get; init; }
    public int? DurationSeconds { get; init; }
    public decimal? SuggestedWeightKg { get; init; }
    public int RestSeconds { get; init; }
    public string? Notes { get; init; }
    public int? GroupNumber { get; init; }
}

internal sealed record CycleDoc
{
    public string Name { get; init; } = "";
    public DateOnly StartDate { get; init; }
    public DateOnly? EndedOn { get; init; }
    public string? Notes { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public List<CyclePhaseDoc> Phases { get; init; } = [];
}

internal sealed record CyclePhaseDoc
{
    public Guid Id { get; init; }
    public int SortOrder { get; init; }
    public CyclePhaseKind Kind { get; init; }
    public int Weeks { get; init; }
    public Guid? ProgramId { get; init; }
    public string? Notes { get; init; }
}

/// <summary>Treino concluído com o snapshot inteiro (nomes, planejamento, imagem), exercícios e séries.</summary>
internal sealed record SessionDoc
{
    public Guid? ProgramId { get; init; }
    public Guid? TemplateId { get; init; }
    public Guid? TemplateVersionId { get; init; }
    public Guid? TemplateLineageId { get; init; }
    public string? ProgramName { get; init; }
    public string Name { get; init; } = "";
    public int? TemplateVersionNumber { get; init; }
    public DateOnly SessionDate { get; init; }
    public DateTime StartedAt { get; init; }
    public DateTime? EndedAt { get; init; }
    public int PausedSeconds { get; init; }
    public int? DurationSeconds { get; init; }
    public string? Notes { get; init; }
    public decimal TotalVolumeKg { get; init; }
    public int TotalSets { get; init; }
    public int TotalReps { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public List<SessionExerciseDoc> Exercises { get; init; } = [];
}

internal sealed record SessionExerciseDoc
{
    public Guid Id { get; init; }
    public string Exercise { get; init; } = "";
    public Guid? TemplateExerciseId { get; init; }
    public int SortOrder { get; init; }
    public string ExerciseName { get; init; } = "";
    public string? ExerciseNameEn { get; init; }
    public int MuscleGroupId { get; init; }
    public EquipmentType Equipment { get; init; }
    public ExerciseType ExerciseType { get; init; }
    public bool IsUnilateral { get; init; }
    public string? ImagePath { get; init; }
    public int PlannedSets { get; init; }
    public int WarmupSets { get; init; }
    public int? RepsMin { get; init; }
    public int? RepsMax { get; init; }
    public int? PlannedDurationSeconds { get; init; }
    public decimal? SuggestedWeightKg { get; init; }
    public int RestSeconds { get; init; }
    public string? PlannedNotes { get; init; }
    public string? Notes { get; init; }
    public int? GroupNumber { get; init; }
    public string? ReplacedExercise { get; init; }
    public string? ReplacedExerciseName { get; init; }
    public List<SessionSetDoc> Sets { get; init; } = [];
}

internal sealed record SessionSetDoc
{
    public Guid Id { get; init; }
    public int SetNumber { get; init; }
    public SetType SetType { get; init; }
    public int? TargetReps { get; init; }
    public decimal? TargetWeightKg { get; init; }
    public int? Reps { get; init; }
    public decimal? WeightKg { get; init; }
    public int? DurationSeconds { get; init; }
    public decimal? DistanceMeters { get; init; }
    public decimal? Rpe { get; init; }
    public int? Rir { get; init; }
    public bool IsCompleted { get; init; }
    public DateTime? CompletedAt { get; init; }
    public string? Notes { get; init; }
}

internal sealed record FoodEntryDoc
{
    public DateOnly Date { get; init; }
    public MealType Meal { get; init; }
    public int SortOrder { get; init; }
    public string Food { get; init; } = "";
    public string FoodName { get; init; } = "";
    public FoodUnit Unit { get; init; }
    public decimal ReferenceAmount { get; init; }
    public decimal ReferenceEnergyKcal { get; init; }
    public decimal? ReferenceProteinG { get; init; }
    public decimal? ReferenceCarbsG { get; init; }
    public decimal? ReferenceFatG { get; init; }
    public decimal? ReferenceFiberG { get; init; }
    public decimal Quantity { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record FavoriteMealDoc
{
    public string Name { get; init; } = "";
    public MealType Meal { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public List<FavoriteMealItemDoc> Items { get; init; } = [];
}

internal sealed record FavoriteMealItemDoc
{
    public Guid Id { get; init; }
    public string Food { get; init; } = "";
    public decimal Quantity { get; init; }
    public int SortOrder { get; init; }
}

internal sealed record WaterDoc
{
    public DateOnly Date { get; init; }
    public DateTime LoggedAt { get; init; }
    public int AmountMl { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record BodyMeasurementDoc
{
    public DateTime MeasuredAt { get; init; }
    public DateOnly MeasuredOn { get; init; }
    public decimal? WeightKg { get; init; }
    public decimal? BodyFatPercent { get; init; }
    public decimal? LeanMassKg { get; init; }
    public decimal? FatMassKg { get; init; }
    public decimal? MuscleMassKg { get; init; }
    public string? Notes { get; init; }
    public DataSource Source { get; init; }
    public string? ExternalId { get; init; }
    public string? Origin { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record CircumferenceDoc
{
    public DateOnly MeasuredOn { get; init; }
    public CircumferenceSite Site { get; init; }
    public decimal ValueCm { get; init; }
    public DataSource Source { get; init; }
    public string? ExternalId { get; init; }
    public string? Origin { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record DailyValueDoc
{
    public DateOnly Date { get; init; }
    public DailyMetric Metric { get; init; }
    public DataSource Source { get; init; }
    public decimal Value { get; init; }
    public string? Origin { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

internal sealed record ActivityDoc
{
    public DateTime StartedAt { get; init; }
    public DateTime EndedAt { get; init; }
    public DateOnly Date { get; init; }
    public ActivityKind Kind { get; init; }
    public string? Title { get; init; }
    public decimal? DistanceMeters { get; init; }
    public decimal? ActiveEnergyKcal { get; init; }
    public int? Steps { get; init; }
    public int? AverageHeartRate { get; init; }
    public string? Notes { get; init; }
    public DataSource Source { get; init; }
    public string? ExternalId { get; init; }
    public string? Origin { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

/// <summary>
/// JSON canônico dos documentos: compacto, camelCase, nulos omitidos, datas em UTC com 7 casas e decimais sem zeros
/// à direita (o banco guarda decimal como REAL). Os mesmos valores geram sempre os mesmos bytes, em qualquer aparelho,
/// e o hash dos bytes detecta mudanças.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    Converters = [typeof(SyncUtcDateTimeConverter), typeof(SyncDecimalConverter)])]
[JsonSerializable(typeof(ProfileDoc))]
[JsonSerializable(typeof(SettingsDoc))]
[JsonSerializable(typeof(ExerciseDoc))]
[JsonSerializable(typeof(ExerciseStateDoc))]
[JsonSerializable(typeof(FoodDoc))]
[JsonSerializable(typeof(FoodStateDoc))]
[JsonSerializable(typeof(ProgramDoc))]
[JsonSerializable(typeof(TemplateDoc))]
[JsonSerializable(typeof(TemplateVersionDoc))]
[JsonSerializable(typeof(CycleDoc))]
[JsonSerializable(typeof(SessionDoc))]
[JsonSerializable(typeof(FoodEntryDoc))]
[JsonSerializable(typeof(FavoriteMealDoc))]
[JsonSerializable(typeof(WaterDoc))]
[JsonSerializable(typeof(BodyMeasurementDoc))]
[JsonSerializable(typeof(CircumferenceDoc))]
[JsonSerializable(typeof(DailyValueDoc))]
[JsonSerializable(typeof(ActivityDoc))]
internal sealed partial class SyncJsonContext : JsonSerializerContext;

internal static class SyncJson
{
    public static byte[] Write<T>(T doc, JsonTypeInfo<T> info) => JsonSerializer.SerializeToUtf8Bytes(doc, info);

    public static string Text<T>(T doc, JsonTypeInfo<T> info) => JsonSerializer.Serialize(doc, info);

    public static T Read<T>(byte[] data, JsonTypeInfo<T> info) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(data, info) ?? throw new SyncDataException(Application.Sync.SyncIssue.InvalidData, "documento vazio");
        }
        catch (JsonException ex)
        {
            // Campo que este app não conhece: documento de uma versão mais nova (não é dado inválido).
            if (HasUnknownMember(data, info))
                throw new SyncDataException(Application.Sync.SyncIssue.UnsupportedDocument, "campo desconhecido");
            throw new SyncDataException(Application.Sync.SyncIssue.InvalidData, ex.Message);
        }
    }

    private static bool HasUnknownMember(byte[] data, JsonTypeInfo info)
    {
        try
        {
            using var json = JsonDocument.Parse(data);
            return HasUnknownMember(json.RootElement, info);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Compara os nomes do JSON com o contrato gerado (objetos e listas de objetos, em qualquer nível).</summary>
    private static bool HasUnknownMember(JsonElement element, JsonTypeInfo info)
    {
        if (info.Kind == JsonTypeInfoKind.Object && element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var known = info.Properties.FirstOrDefault(p => p.Name == property.Name);
                if (known is null) return true;
                if (HasUnknownMember(property.Value, info.Options.GetTypeInfo(known.PropertyType))) return true;
            }
        }
        else if (info.Kind == JsonTypeInfoKind.Enumerable && element.ValueKind == JsonValueKind.Array && info.ElementType is { } elementType)
        {
            var elementInfo = info.Options.GetTypeInfo(elementType);
            foreach (var item in element.EnumerateArray())
                if (HasUnknownMember(item, elementInfo)) return true;
        }
        return false;
    }
}

/// <summary>Datas sempre em UTC, com todos os ticks ("2026-12-05T15:00:00.0000000Z").</summary>
internal sealed class SyncUtcDateTimeConverter : JsonConverter<DateTime>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String
            || !DateTime.TryParseExact(reader.GetString(), Format, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value))
            throw new JsonException("Data inválida.");
        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        var utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        writer.WriteStringValue(utc.ToString(Format, CultureInfo.InvariantCulture));
    }
}

/// <summary>Decimal sem zeros à direita: 82,50 e 82,5 viram os mesmos bytes ("82.5").</summary>
internal sealed class SyncDecimalConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number ? reader.GetDecimal() : throw new JsonException("Número inválido.");

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(Normalize(value));

    /// <summary>Remove os zeros à direita mantendo o valor (dividir por 1,000… reduz a escala ao mínimo).</summary>
    public static decimal Normalize(decimal value) => value / 1.0000000000000000000000000000m;
}

/// <summary>Documento recebido que não pode ser aplicado (ainda ou nunca).</summary>
internal sealed class SyncDataException(Application.Sync.SyncIssue issue, string detail) : Exception(detail)
{
    public Application.Sync.SyncIssue Issue { get; } = issue;
}
