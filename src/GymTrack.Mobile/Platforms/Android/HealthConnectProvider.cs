using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Android.Content;
using Android.Content.PM;
using Android.Health.Connect;
using Android.Health.Connect.DataTypes;
using Android.Runtime;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using AApplication = Android.App.Application;
using AOutcomeReceiver = Android.OS.IOutcomeReceiver;
using ASdkExtensions = Android.OS.Ext.SdkExtensions;
using JExecutor = Java.Util.Concurrent.IExecutor;
using JInstant = Java.Time.Instant;
using JLocalDateTime = Java.Time.LocalDateTime;
using JZoneOffset = Java.Time.ZoneOffset;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>Cria o provedor do Health Connect conforme a versão do sistema.</summary>
public static class HealthConnect
{
    public const string Name = "Health Connect";

    public const string OldAndroidReason =
        "Neste aparelho (Android anterior ao 14), o GymTrack ainda não lê o Health Connect. " +
        "Você pode importar a atividade por arquivo CSV.";

    public static IHealthDataProvider CreateProvider()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            return new HealthConnectProvider();
        return new UnavailableHealthDataProvider(DataSource.HealthConnect, Name, OldAndroidReason);
    }
}

/// <summary>
/// Leitura do Health Connect pela API do próprio sistema (android.health.connect, Android 14 ou mais novo), sem
/// biblioteca externa. Só leitura: o GymTrack não grava nem altera nada no Health Connect.
/// <list type="bullet">
/// <item>Totais diários: agregação do próprio Health Connect por dia local, que já resolve a sobreposição entre apps
/// (o mesmo passo contado pelo relógio e pelo celular entra uma vez).</item>
/// <item>Exercícios: sessões lidas uma a uma; distância e energia de cada sessão vêm dos registros do mesmo app de
/// origem no intervalo da sessão (proporcionais à sobreposição), nunca de outros apps.</item>
/// <item>Uma categoria só conta como concedida com todas as suas permissões (composição: gordura e massa magra;
/// frequência cardíaca: média e repouso), para que nada já importado seja tratado como removido na origem.</item>
/// </list>
/// Os objetos Java de cada registro são liberados assim que lidos, para não esgotar as referências globais em leituras
/// grandes. Leituras só com o app aberto: o sistema não entrega dados de outros apps em segundo plano.
/// </summary>
[SupportedOSPlatform("android34.0")]
public sealed class HealthConnectProvider : IHealthDataProvider
{
    /// <summary>Permissão de leitura de mais de 30 dias antes da primeira permissão (Android 15, ou 14 atualizado).</summary>
    public const string HistoryPermission = "android.permission.health.READ_HEALTH_DATA_HISTORY";

    private const HealthDataCategory AllCategories =
        HealthDataCategory.Steps | HealthDataCategory.Distance | HealthDataCategory.ActiveEnergy | HealthDataCategory.Exercise
        | HealthDataCategory.Weight | HealthDataCategory.BodyComposition | HealthDataCategory.HeartRate;

    /// <summary>Registros por página (máximo aceito pelo Health Connect).</summary>
    private const int PageSize = 5000;

    /// <summary>Proteção contra paginação sem fim.</summary>
    private const int MaxPages = 200;

    /// <summary>Permissões de leitura de cada categoria (todas precisam estar concedidas).</summary>
    public static IReadOnlyList<(HealthDataCategory Category, string[] Permissions)> CategoryPermissions { get; } =
    [
        (HealthDataCategory.Steps, new[] { "android.permission.health.READ_STEPS" }),
        (HealthDataCategory.Distance, new[] { "android.permission.health.READ_DISTANCE" }),
        (HealthDataCategory.ActiveEnergy, new[] { "android.permission.health.READ_ACTIVE_CALORIES_BURNED" }),
        (HealthDataCategory.Exercise, new[] { "android.permission.health.READ_EXERCISE" }),
        (HealthDataCategory.Weight, new[] { "android.permission.health.READ_WEIGHT" }),
        (HealthDataCategory.BodyComposition, new[] { "android.permission.health.READ_BODY_FAT", "android.permission.health.READ_LEAN_BODY_MASS" }),
        (HealthDataCategory.HeartRate, new[] { "android.permission.health.READ_HEART_RATE", "android.permission.health.READ_RESTING_HEART_RATE" })
    ];

    /// <summary>Apps comuns de origem (nome exibido); os demais pelo nome instalado ou, sem ele, pelo pacote.</summary>
    private static readonly Dictionary<string, string> KnownApps = new(StringComparer.Ordinal)
    {
        ["com.google.android.apps.healthdata"] = "Health Connect",
        ["com.sec.android.app.shealth"] = "Samsung Health",
        ["com.google.android.apps.fitness"] = "Google Fit",
        ["com.fitbit.FitbitMobile"] = "Fitbit",
        ["com.garmin.android.apps.connectmobile"] = "Garmin Connect",
        ["com.strava"] = "Strava",
        ["com.withings.wiscale2"] = "Withings",
        ["com.ouraring.oura"] = "Oura"
    };

    private static readonly ConcurrentDictionary<string, string> AppLabels = new(StringComparer.Ordinal);

    private readonly Lazy<HealthConnectManager?> _manager = new(GetManager);
    private readonly Lazy<JExecutor> _executor = new(() => Java.Util.Concurrent.Executors.NewSingleThreadExecutor()!);

    public DataSource Source => DataSource.HealthConnect;
    public string Name => HealthConnect.Name;
    public HealthDataCategory SupportedCategories => AllCategories;

    public bool SupportsHistoryAccess =>
        OperatingSystem.IsAndroidVersionAtLeast(35) || ASdkExtensions.GetExtensionVersion(34) >= 13;

    public HealthPlatformStatus GetStatus() =>
        _manager.Value is null
            ? new HealthPlatformStatus(false, "O Health Connect não está disponível neste aparelho.")
            : new HealthPlatformStatus(true, null);

    public Task<HealthDataCategory> GetGrantedAsync(CancellationToken ct = default) =>
        Task.FromResult(_manager.Value is null ? HealthDataCategory.None : Granted());

    public Task<bool> HasHistoryAccessAsync(CancellationToken ct = default) =>
        Task.FromResult(_manager.Value is not null && SupportsHistoryAccess && IsGranted(HistoryPermission));

    public async Task<HealthDataCategory> RequestAccessAsync(HealthDataCategory categories, bool history)
    {
        if (_manager.Value is null) return HealthDataCategory.None;
        var permissions = CategoryPermissions
            .Where(p => (categories & p.Category) != 0)
            .SelectMany(p => p.Permissions)
            .ToList();
        if (history && SupportsHistoryAccess) permissions.Add(HistoryPermission);
        var missing = permissions.Where(p => !IsGranted(p)).Distinct().ToArray();
        if (missing.Length > 0)
            await MainThread.InvokeOnMainThreadAsync(() => new HealthPermissionRequest(missing).RequestAsync());
        return Granted() & categories;
    }

    public Task<bool> OpenPermissionSettingsAsync()
    {
        var context = AApplication.Context;
        try
        {
            var intent = new Intent(HealthConnectManager.ActionManageHealthPermissions);
            intent.PutExtra(Intent.ExtraPackageName, context.PackageName);
            intent.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
        catch (ActivityNotFoundException)
        {
            Microsoft.Maui.ApplicationModel.AppInfo.Current.ShowSettingsUI();
        }
        return Task.FromResult(true);
    }

    // ---------- Totais diários ----------

    private sealed record DailyType(DailyMetric Metric, AggregationType Type, Func<Java.Lang.Object, double?> Read);

    private static IReadOnlyList<DailyType> DailyTypes() =>
    [
        new(DailyMetric.Steps, StepsRecord.StepsCountTotal!, v => v.JavaCast<Java.Lang.Long>()?.LongValue()),
        new(DailyMetric.Distance, DistanceRecord.DistanceTotal!, v => v.JavaCast<global::Android.Health.Connect.DataTypes.Units.Length>()?.InMeters),
        new(DailyMetric.ActiveEnergy, ActiveCaloriesBurnedRecord.ActiveCaloriesTotal!, v => Kcal(v.JavaCast<global::Android.Health.Connect.DataTypes.Units.Energy>())),
        new(DailyMetric.AverageHeartRate, HeartRateRecord.BpmAvg!, v => v.JavaCast<Java.Lang.Long>()?.LongValue()),
        new(DailyMetric.RestingHeartRate, RestingHeartRateRecord.BpmAvg!, v => v.JavaCast<Java.Lang.Long>()?.LongValue())
    ];

    public Task<IReadOnlyList<HealthDailyTotal>> ReadDailyTotalsAsync(DateOnly from, DateOnly to, HealthDataCategory categories,
        CancellationToken ct = default) =>
        GuardAsync<IReadOnlyList<HealthDailyTotal>>(async manager =>
        {
            var types = DailyTypes().Where(t => (categories & DailyMetricRules.Category(t.Metric)) != 0).ToList();
            if (types.Count == 0 || to < from) return [];

            using var start = LocalMidnight(from);
            using var end = LocalMidnight(to.AddDays(1));
            using var filter = new LocalTimeRangeFilter.Builder().SetStartTime(start)!.SetEndTime(end)!.Build()!;
            using var builder = new AggregateRecordsRequest.Builder(filter);
            foreach (var type in types) builder.AddAggregationType(type.Type);
            using var request = builder.Build()!;
            using var period = Java.Time.Period.OfDays(1)!;

            using var result = await CallAsync((executor, receiver) => manager.AggregateGroupByPeriod(request, period, executor, receiver), ct);
            var totals = new List<HealthDailyTotal>();
            foreach (var item in Items(result))
            {
                using (item)
                using (var group = item.JavaCast<AggregateRecordsGroupedByPeriodResponse>()!)
                {
                    DateOnly date;
                    using (var groupStart = group.StartTime) date = new DateOnly(groupStart.Year, groupStart.MonthValue, groupStart.DayOfMonth);
                    if (date < from || date > to) continue;
                    foreach (var type in types)
                    {
                        using var raw = group.Get(type.Type);
                        if (raw is null || ToDecimal(type.Read(raw)) is not { } value) continue;
                        totals.Add(new HealthDailyTotal(date, type.Metric, value, DailyOrigin(group, type.Type)));
                    }
                }
            }
            return totals;
        }, ct);

    /// <summary>Apps que contribuíram para o total do dia (só no Android 15 ou mais novo).</summary>
    private static string? DailyOrigin(AggregateRecordsGroupedByPeriodResponse group, AggregationType type)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(35)) return null;
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var origin in group.GetDataOrigins(type))
            using (origin)
                if (AppLabel(origin.PackageName) is { } label) names.Add(label);
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    // ---------- Exercícios ----------

    private sealed record SessionRow(string Id, string? Package, long StartMs, long EndMs, int StartOffset, ExerciseSessionTypeEnum Type,
        string? Title, string? Notes);

    private sealed record IntervalValue(string? Package, long StartMs, long EndMs, double Value);

    public Task<IReadOnlyList<HealthExerciseRecord>> ReadExercisesAsync(DateOnly from, DateOnly to, HealthDataCategory metrics,
        CancellationToken ct = default) =>
        GuardAsync<IReadOnlyList<HealthExerciseRecord>>(async manager =>
        {
            // Faixa ampliada em um dia de cada lado (fusos); o dia de cada sessão vem do horário local do início.
            var sessions = (await ReadAllAsync<ExerciseSessionRecord, SessionRow>(manager, from.AddDays(-1), to.AddDays(2), r =>
                {
                    var (id, package) = Identity(r);
                    return new SessionRow(id, package, Millis(r.StartTime), Millis(r.EndTime), Offset(r.StartZoneOffset), r.ExerciseType,
                        Clean(r.Title), Clean(r.Notes));
                }, ct))
                .Where(s => s.EndMs >= s.StartMs && LocalDate(s.StartMs, s.StartOffset) is var date && date >= from && date <= to)
                .ToList();
            if (sessions.Count == 0) return [];

            var first = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(sessions.Min(s => s.StartMs)).UtcDateTime).AddDays(-1);
            var last = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(sessions.Max(s => s.EndMs)).UtcDateTime).AddDays(2);
            IReadOnlyList<IntervalValue> distances = (metrics & HealthDataCategory.Distance) != 0
                ? await ReadAllAsync<DistanceRecord, IntervalValue>(manager, first, last, r =>
                {
                    using var distance = r.Distance;
                    return new IntervalValue(Identity(r).Package, Millis(r.StartTime), Millis(r.EndTime), distance?.InMeters ?? 0);
                }, ct)
                : [];
            IReadOnlyList<IntervalValue> energies = (metrics & HealthDataCategory.ActiveEnergy) != 0
                ? await ReadAllAsync<ActiveCaloriesBurnedRecord, IntervalValue>(manager, first, last, r =>
                {
                    using var energy = r.Energy;
                    return new IntervalValue(Identity(r).Package, Millis(r.StartTime), Millis(r.EndTime), Kcal(energy) ?? 0);
                }, ct)
                : [];

            return sessions.Select(s => new HealthExerciseRecord(
                    s.Id,
                    DateTimeOffset.FromUnixTimeMilliseconds(s.StartMs).UtcDateTime,
                    DateTimeOffset.FromUnixTimeMilliseconds(s.EndMs).UtcDateTime,
                    LocalDate(s.StartMs, s.StartOffset),
                    KindOf(s.Type),
                    s.Title,
                    s.Notes,
                    ToDecimal(SumWithin(distances, s)),
                    ToDecimal(SumWithin(energies, s)),
                    AppLabel(s.Package)))
                .ToList();
        }, ct);

    /// <summary>
    /// Soma dos registros do mesmo app que se sobrepõem à sessão, cada um proporcional à parte dentro dela.
    /// Sem registros, nulo (desconhecido), nunca zero.
    /// </summary>
    private static double? SumWithin(IReadOnlyList<IntervalValue> values, SessionRow session)
    {
        double? sum = null;
        foreach (var v in values)
        {
            if (v.Package != session.Package || v.EndMs < session.StartMs || v.StartMs > session.EndMs) continue;
            var length = v.EndMs - v.StartMs;
            var overlap = Math.Min(v.EndMs, session.EndMs) - Math.Max(v.StartMs, session.StartMs);
            if (length > 0 && overlap <= 0) continue;
            var share = length <= 0 ? 1d : (double)overlap / length;
            sum = (sum ?? 0) + v.Value * share;
        }
        return sum;
    }

    public static ActivityKind KindOf(ExerciseSessionTypeEnum type) => type switch
    {
        ExerciseSessionTypeEnum.Walking => ActivityKind.Walking,
        ExerciseSessionTypeEnum.Running or ExerciseSessionTypeEnum.RunningTreadmill => ActivityKind.Running,
        ExerciseSessionTypeEnum.Biking or ExerciseSessionTypeEnum.BikingStationary => ActivityKind.Cycling,
        ExerciseSessionTypeEnum.SwimmingOpenWater or ExerciseSessionTypeEnum.SwimmingPool => ActivityKind.Swimming,
        ExerciseSessionTypeEnum.Hiking => ActivityKind.Hiking,
        ExerciseSessionTypeEnum.StrengthTraining or ExerciseSessionTypeEnum.Weightlifting or ExerciseSessionTypeEnum.Calisthenics
            => ActivityKind.StrengthTraining,
        ExerciseSessionTypeEnum.Yoga => ActivityKind.Yoga,
        ExerciseSessionTypeEnum.Pilates => ActivityKind.Pilates,
        ExerciseSessionTypeEnum.Dancing => ActivityKind.Dancing,
        ExerciseSessionTypeEnum.Elliptical => ActivityKind.Elliptical,
        ExerciseSessionTypeEnum.Rowing or ExerciseSessionTypeEnum.RowingMachine or ExerciseSessionTypeEnum.Paddling => ActivityKind.Rowing,
        ExerciseSessionTypeEnum.StairClimbing or ExerciseSessionTypeEnum.StairClimbingMachine => ActivityKind.StairClimbing,
        ExerciseSessionTypeEnum.HighIntensityIntervalTraining or ExerciseSessionTypeEnum.BootCamp => ActivityKind.Hiit,
        ExerciseSessionTypeEnum.MartialArts or ExerciseSessionTypeEnum.Boxing or ExerciseSessionTypeEnum.Fencing => ActivityKind.MartialArts,
        ExerciseSessionTypeEnum.Stretching => ActivityKind.Stretching,
        ExerciseSessionTypeEnum.Badminton or ExerciseSessionTypeEnum.Baseball or ExerciseSessionTypeEnum.Basketball
            or ExerciseSessionTypeEnum.Cricket or ExerciseSessionTypeEnum.FootballAmerican or ExerciseSessionTypeEnum.FootballAustralian
            or ExerciseSessionTypeEnum.FrisbeeDisc or ExerciseSessionTypeEnum.Golf or ExerciseSessionTypeEnum.Handball
            or ExerciseSessionTypeEnum.IceHockey or ExerciseSessionTypeEnum.Racquetball or ExerciseSessionTypeEnum.RollerHockey
            or ExerciseSessionTypeEnum.Rugby or ExerciseSessionTypeEnum.Soccer or ExerciseSessionTypeEnum.Softball
            or ExerciseSessionTypeEnum.Squash or ExerciseSessionTypeEnum.TableTennis or ExerciseSessionTypeEnum.Tennis
            or ExerciseSessionTypeEnum.Volleyball or ExerciseSessionTypeEnum.WaterPolo => ActivityKind.Sports,
        _ => ActivityKind.Other
    };

    // ---------- Corpo ----------

    public Task<IReadOnlyList<HealthBodyRecord>> ReadBodyAsync(DateOnly from, DateOnly to, HealthDataCategory categories,
        CancellationToken ct = default) =>
        GuardAsync<IReadOnlyList<HealthBodyRecord>>(async manager =>
        {
            var records = new List<HealthBodyRecord>();
            if ((categories & HealthDataCategory.Weight) != 0)
                records.AddRange((await ReadAllAsync<WeightRecord, HealthBodyRecord?>(manager, from.AddDays(-1), to.AddDays(2), r =>
                {
                    using var weight = r.Weight;
                    return Body(r, HealthBodyMetric.Weight, weight is null ? null : weight.InGrams / 1000d);
                }, ct)).OfType<HealthBodyRecord>());
            if ((categories & HealthDataCategory.BodyComposition) != 0)
            {
                records.AddRange((await ReadAllAsync<BodyFatRecord, HealthBodyRecord?>(manager, from.AddDays(-1), to.AddDays(2), r =>
                {
                    using var percentage = r.Percentage;
                    return Body(r, HealthBodyMetric.BodyFat, percentage?.Value);
                }, ct)).OfType<HealthBodyRecord>());
                records.AddRange((await ReadAllAsync<LeanBodyMassRecord, HealthBodyRecord?>(manager, from.AddDays(-1), to.AddDays(2), r =>
                {
                    using var mass = r.Mass;
                    return Body(r, HealthBodyMetric.LeanMass, mass is null ? null : mass.InGrams / 1000d);
                }, ct)).OfType<HealthBodyRecord>());
            }
            return records.Where(r => r.Date >= from && r.Date <= to).ToList();
        }, ct);

    private static HealthBodyRecord? Body(InstantRecord record, HealthBodyMetric metric, double? value)
    {
        if (ToDecimal(value) is not { } number) return null;
        var (id, package) = Identity(record);
        var ms = Millis(record.Time);
        return new HealthBodyRecord(id, DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime, LocalDate(ms, Offset(record.ZoneOffset)),
            metric, number, AppLabel(package));
    }

    // ---------- Chamadas ao Health Connect ----------

    private static HealthConnectManager? GetManager()
    {
        try
        {
            using var type = Java.Lang.Class.FromType(typeof(HealthConnectManager));
            return AApplication.Context.GetSystemService(type)?.JavaCast<HealthConnectManager>();
        }
        catch (Java.Lang.Throwable)
        {
            return null;
        }
    }

    /// <summary>Confere a disponibilidade e converte qualquer falha da plataforma em <see cref="HealthDataException"/>.</summary>
    private async Task<T> GuardAsync<T>(Func<HealthConnectManager, Task<T>> read, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var manager = _manager.Value
                      ?? throw new HealthDataException(HealthReadError.Unavailable, "O Health Connect não está disponível neste aparelho.");
        try
        {
            return await read(manager);
        }
        catch (Exception e) when (e is not HealthDataException and not OperationCanceledException)
        {
            throw Map(e);
        }
    }

    /// <summary>Uma chamada assíncrona do Health Connect (resultado entregue no executor do app).</summary>
    private async Task<Java.Lang.Object?> CallAsync(Action<JExecutor, AOutcomeReceiver> start, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<Java.Lang.Object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = ct.Register(() => completion.TrySetCanceled(ct));
        start(_executor.Value, new Receiver(completion));
        return await completion.Task;
    }

    /// <summary>Todas as páginas de um tipo de registro, convertendo cada um e liberando o objeto Java em seguida.</summary>
    private async Task<IReadOnlyList<TOut>> ReadAllAsync<TRecord, TOut>(HealthConnectManager manager, DateOnly fromUtc, DateOnly toUtc,
        Func<TRecord, TOut> convert, CancellationToken ct) where TRecord : Java.Lang.Object
    {
        using var start = InstantOf(fromUtc);
        using var end = InstantOf(toUtc);
        using var filter = new TimeInstantRangeFilter.Builder().SetStartTime(start)!.SetEndTime(end)!.Build()!;
        using var recordType = Java.Lang.Class.FromType(typeof(TRecord));
        var results = new List<TOut>();
        long? pageToken = null;
        for (var page = 0; page < MaxPages; page++)
        {
            using var builder = new ReadRecordsRequestUsingFilters.Builder(recordType);
            builder.SetTimeRangeFilter(filter);
            builder.SetPageSize(PageSize);
            if (pageToken is { } token) builder.SetPageToken(token);
            using var request = builder.Build()!;
            using var result = await CallAsync((executor, receiver) => manager.ReadRecords(request, executor, receiver), ct);
            using var response = result?.JavaCast<ReadRecordsResponse>()
                                 ?? throw new HealthDataException(HealthReadError.Failed, "O Health Connect não devolveu os registros pedidos.");
            var records = response.Records;
            try
            {
                foreach (var item in records)
                {
                    if (item is not Java.Lang.Object javaObject) continue;
                    using (javaObject)
                    using (var record = javaObject.JavaCast<TRecord>()!)
                        results.Add(convert(record));
                }
            }
            finally
            {
                (records as IDisposable)?.Dispose();
            }
            ct.ThrowIfCancellationRequested();
            if (response.NextPageToken == -1) break;
            pageToken = response.NextPageToken;
        }
        return results;
    }

    private static IEnumerable<Java.Lang.Object> Items(Java.Lang.Object? list)
    {
        if (list is null) yield break;
        using var items = list.JavaCast<Java.Util.IList>()!;
        var count = items.Size();
        for (var i = 0; i < count; i++)
            if (items.Get(i) is { } item) yield return item;
    }

    private static HealthDataException Map(object? error) => error switch
    {
        HealthDataException e => e,
        HealthConnectException e => e.ErrorCode switch
        {
            HealthConnectExceptionErrorReason.RateLimitExceeded =>
                new HealthDataException(HealthReadError.RateLimited, "O Health Connect limitou as leituras por agora. Tente de novo mais tarde.", e),
            HealthConnectExceptionErrorReason.Security =>
                new HealthDataException(HealthReadError.PermissionDenied, "O Health Connect negou a leitura. Confira as permissões do GymTrack.", e),
            HealthConnectExceptionErrorReason.DataSyncInProgress =>
                new HealthDataException(HealthReadError.Unavailable, "O Health Connect está atualizando os dados. Tente de novo em alguns minutos.", e),
            HealthConnectExceptionErrorReason.UnsupportedOperation =>
                new HealthDataException(HealthReadError.Unavailable, "A versão do Health Connect deste aparelho não oferece essa leitura.", e),
            _ => new HealthDataException(HealthReadError.Failed, "O Health Connect não conseguiu concluir a leitura. Tente de novo mais tarde.", e)
        },
        Java.Lang.SecurityException e =>
            new HealthDataException(HealthReadError.PermissionDenied, "O Health Connect negou a leitura. Confira as permissões do GymTrack.", e),
        Exception e => new HealthDataException(HealthReadError.Failed, "O Health Connect não conseguiu concluir a leitura. Tente de novo mais tarde.", e),
        _ => new HealthDataException(HealthReadError.Failed, "O Health Connect não conseguiu concluir a leitura. Tente de novo mais tarde.")
    };

    /// <summary>Recebe o resultado (ou o erro) de uma chamada do Health Connect.</summary>
    private sealed class Receiver(TaskCompletionSource<Java.Lang.Object?> completion) : Java.Lang.Object, AOutcomeReceiver
    {
        public void OnResult(Java.Lang.Object? result) => completion.TrySetResult(result);

        /// <summary>O erro chega como objeto Java; a exceção gerenciada correspondente é recuperada pelo identificador.</summary>
        public void OnError(Java.Lang.Object? error)
        {
            object? exception = error;
            if (error is not null && error.Handle != IntPtr.Zero)
                exception = Java.Lang.Object.GetObject<Java.Lang.Throwable>(error.Handle, JniHandleOwnership.DoNotTransfer) ?? exception;
            completion.TrySetException(Map(exception));
        }
    }

    /// <summary>Pedido das permissões de saúde pela tela do próprio Health Connect.</summary>
    private sealed class HealthPermissionRequest(string[] permissions) : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            permissions.Select(p => (p, true)).ToArray();
    }

    // ---------- Conversões ----------

    private static HealthDataCategory Granted()
    {
        var granted = HealthDataCategory.None;
        foreach (var (category, permissions) in CategoryPermissions)
            if (permissions.All(IsGranted)) granted |= category;
        return granted;
    }

    private static bool IsGranted(string permission) => AApplication.Context.CheckSelfPermission(permission) == Permission.Granted;

    private static (string Id, string? Package) Identity(Record record)
    {
        using var metadata = record.Metadata;
        using var origin = metadata.DataOrigin;
        return (metadata.Id, origin?.PackageName);
    }

    private static long Millis(JInstant? instant)
    {
        using (instant) return instant?.ToEpochMilli() ?? 0;
    }

    /// <summary>Fuso gravado com o registro; sem ele, o do aparelho.</summary>
    private static int Offset(JZoneOffset? offset)
    {
        using (offset) return offset?.TotalSeconds ?? int.MinValue;
    }

    private static DateOnly LocalDate(long utcMs, int offsetSeconds)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(utcMs).UtcDateTime;
        var offset = offsetSeconds == int.MinValue ? TimeZoneInfo.Local.GetUtcOffset(utc) : TimeSpan.FromSeconds(offsetSeconds);
        return DateOnly.FromDateTime(utc + offset);
    }

    private static JLocalDateTime LocalMidnight(DateOnly date) => JLocalDateTime.Of(date.Year, date.Month, date.Day, 0, 0)!;

    private static JInstant InstantOf(DateOnly utcDate) =>
        JInstant.OfEpochMilli(new DateTimeOffset(utcDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeMilliseconds())!;

    /// <summary>Energia do Health Connect (em calorias) convertida para kcal.</summary>
    private static double? Kcal(global::Android.Health.Connect.DataTypes.Units.Energy? energy)
    {
        using (energy) return energy is null ? null : energy.InCalories / 1000d;
    }

    private static decimal? ToDecimal(double? value) =>
        value is { } v && double.IsFinite(v) && Math.Abs(v) < 1e12 ? (decimal)v : null;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Nome do app de origem: conhecido, instalado (visível pelo &lt;queries&gt; do manifesto) ou o pacote.</summary>
    private static string? AppLabel(string? package)
    {
        if (string.IsNullOrWhiteSpace(package)) return null;
        if (KnownApps.TryGetValue(package, out var known)) return known;
        return AppLabels.GetOrAdd(package, static p =>
        {
            try
            {
                var manager = AApplication.Context.PackageManager;
                using var flags = PackageManager.ApplicationInfoFlags.Of(0);
                using var info = manager?.GetApplicationInfo(p, flags);
                var label = info is null ? null : manager!.GetApplicationLabel(info);
                return string.IsNullOrWhiteSpace(label) ? p : label.Trim();
            }
            catch (Exception)
            {
                return p;
            }
        });
    }
}
