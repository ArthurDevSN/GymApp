using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.UnitTests;

/// <summary>GymTrack 2.0, fase 3: uma fonte por dia e métrica, resumos, leitura de CSV e blocos de sincronização.</summary>
public class ActivityRulesTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static DailyHealthValue Value(int day, DailyMetric metric, DataSource source, decimal value, string? origin = null) =>
        new() { Date = Day.AddDays(day), Metric = metric, Source = source, Value = value, Origin = origin };

    [Fact]
    public void One_source_per_day_and_metric_with_manual_first_and_nothing_summed()
    {
        var resolved = ActivitySourcePolicy.Resolve(
        [
            Value(0, DailyMetric.Steps, DataSource.FileImport, 9000),
            Value(0, DailyMetric.Steps, DataSource.HealthConnect, 8000, "Samsung Health"),
            Value(0, DailyMetric.Steps, DataSource.Manual, 7000),
            Value(0, DailyMetric.Distance, DataSource.FileImport, 5200),
            Value(0, DailyMetric.Distance, DataSource.HealthConnect, 6100),
            Value(1, DailyMetric.Steps, DataSource.FileImport, 4000)
        ]);

        Assert.Equal(3, resolved.Count);
        var steps = resolved.Single(v => v.Date == Day && v.Metric == DailyMetric.Steps);
        Assert.Equal((7000m, DataSource.Manual, 3), (steps.Value, steps.Source, steps.SourceCount)); // nunca 24.000
        var distance = resolved.Single(v => v.Metric == DailyMetric.Distance);
        Assert.Equal((6100m, DataSource.HealthConnect), (distance.Value, distance.Source)); // plataforma antes do arquivo
        Assert.Equal(DataSource.FileImport, resolved.Single(v => v.Date == Day.AddDays(1)).Source);
        Assert.True(ActivitySourcePolicy.Rank(DataSource.HealthKit) == ActivitySourcePolicy.Rank(DataSource.HealthConnect));
    }

    [Fact]
    public void Summary_averages_only_days_with_data_and_counts_days_that_reached_the_goal()
    {
        var resolved = ActivitySourcePolicy.Resolve(
        [
            Value(0, DailyMetric.Steps, DataSource.Manual, 10000),
            Value(2, DailyMetric.Steps, DataSource.Manual, 6000),
            Value(3, DailyMetric.Steps, DataSource.Manual, 8001),
            Value(3, DailyMetric.ActiveEnergy, DataSource.Manual, 300)
        ]);
        var summary = ActivityStatistics.Summarize(resolved, DailyMetric.Steps, Day, Day.AddDays(6), goal: 8000);

        Assert.Equal(3, summary.DaysWithData); // o dia 1 sem dados não conta como zero
        Assert.Equal(8000m, summary.Average);
        Assert.Equal(24001m, summary.Total);
        Assert.Equal(2, summary.DaysGoalReached);
        Assert.Equal(Day, summary.Best!.Date);
        var empty = ActivityStatistics.Summarize(resolved, DailyMetric.RestingHeartRate, Day, Day.AddDays(6));
        Assert.Equal((0, (decimal?)null, (int?)null), (empty.DaysWithData, empty.Average, empty.DaysGoalReached));
    }

    [Fact]
    public void Manual_day_is_validated_and_converted_to_the_stored_units()
    {
        var values = ActivityService.Validate(new ActivityDayInput(Day, 8532, 5.25m, 320.4m, 58, null), Day);
        Assert.Equal(8532m, values.Single(v => v.Metric == DailyMetric.Steps).Value);
        Assert.Equal(5250m, values.Single(v => v.Metric == DailyMetric.Distance).Value); // metros
        Assert.Equal(320m, values.Single(v => v.Metric == DailyMetric.ActiveEnergy).Value);
        Assert.Null(values.Single(v => v.Metric == DailyMetric.AverageHeartRate).Value);

        var error = Assert.Throws<ValidationException>(() =>
            ActivityService.Validate(new ActivityDayInput(Day.AddDays(1), 250_000, 600m, null, 10, null), Day));
        Assert.Equal(
        [
            "A data não pode estar no futuro.",
            "Os passos devem ficar entre 0 e 200.000.",
            "A distância deve ficar entre 0 e 500 km.",
            "A frequência cardíaca de repouso deve ficar entre 20 e 250 bpm."
        ], error.Errors);
    }

    [Fact]
    public void Csv_in_the_brazilian_excel_format_is_read_with_decimal_comma_and_thousands_point()
    {
        const string csv = "\uFEFFData;Passos;Distância (km);Energia ativa (kcal);FC de repouso (bpm);FC média (bpm);Fontes\r\n" +
                           "01/12/2026;8.532;6,25;310;58;;Digitado\r\n" +
                           "2026-12-02;10000;7,4;;;72;\r\n" +
                           "\r\n";
        var parsed = ActivityImportService.Parse(csv.TrimStart('\uFEFF'), Day.AddDays(5));

        Assert.Empty(parsed.Issues);
        Assert.Equal(0, parsed.Skipped);
        Assert.Equal(
        [
            (Day, DailyMetric.Steps, 8532m), (Day, DailyMetric.Distance, 6250m), (Day, DailyMetric.ActiveEnergy, 310m),
            (Day, DailyMetric.RestingHeartRate, 58m), (Day.AddDays(1), DailyMetric.Steps, 10000m),
            (Day.AddDays(1), DailyMetric.Distance, 7400m), (Day.AddDays(1), DailyMetric.AverageHeartRate, 72m)
        ], parsed.Values);
    }

    [Fact]
    public void Csv_with_comma_separator_uses_decimal_point_and_english_headers()
    {
        const string csv = "date,steps,distance_km,active_energy_kcal,\"notes, free\"\n2026-12-01,\"8,532\",5.5,250.6,\"a, b\"\n";
        var parsed = ActivityImportService.Parse(csv, Day);

        Assert.Equal(
        [
            (Day, DailyMetric.Steps, 8532m), (Day, DailyMetric.Distance, 5500m), (Day, DailyMetric.ActiveEnergy, 251m)
        ], parsed.Values);
    }

    [Fact]
    public void Invalid_rows_and_values_are_skipped_with_the_line_number_and_repeated_days_keep_the_last_line()
    {
        const string csv = "Data;Passos;FC de repouso (bpm)\n" +
                           "32/13/2026;5000;60\n" +          // linha 2: data inválida
                           "01/12/2026;abc;300\n" +          // linha 3: passos e FC inválidos
                           "10/12/2026;4000;\n" +            // linha 4: futuro
                           "02/12/2026;3000;\n" +
                           "02/12/2026;3500;\n";             // linha 6: dia repetido
        var parsed = ActivityImportService.Parse(csv, Day.AddDays(5));

        Assert.Equal([(Day.AddDays(1), DailyMetric.Steps, 3500m)], parsed.Values);
        Assert.Equal(5, parsed.Skipped);
        Assert.Equal("Linha 2: data inválida (“32/13/2026”).", parsed.Issues[0]);
        Assert.Equal("Linha 3: “abc” não é um número válido em Passos.", parsed.Issues[1]);
        Assert.Equal("Linha 3: A frequência cardíaca de repouso deve ficar entre 20 e 250 bpm.", parsed.Issues[2]);
        Assert.Equal("Linha 4: a data 10/12/2026 está no futuro.", parsed.Issues[3]);
        Assert.StartsWith("Linha 6: o dia 02/12/2026 já apareceu na linha 5", parsed.Issues[4]);
    }

    [Fact]
    public void Csv_without_a_date_and_a_metric_column_is_refused()
    {
        var error = Assert.Throws<ValidationException>(() => ActivityImportService.Parse("Data;Observações\n01/12/2026;x\n", Day));
        Assert.StartsWith("O arquivo não tem as colunas esperadas", error.Errors[0]);
        Assert.Throws<ValidationException>(() => ActivityImportService.Parse("  \n", Day));
    }

    [Fact]
    public void Exported_activity_csv_is_read_back_by_the_importer()
    {
        var resolved = ActivitySourcePolicy.Resolve(
        [
            Value(0, DailyMetric.Steps, DataSource.HealthConnect, 12345, "Samsung Health"),
            Value(0, DailyMetric.Distance, DataSource.Manual, 8765),
            Value(1, DailyMetric.AverageHeartRate, DataSource.FileImport, 71, "antigo.csv")
        ]);
        var csv = CsvExportService.BuildActivity(resolved);
        Assert.StartsWith("Data;Passos;Distância (km);Energia ativa (kcal);FC de repouso (bpm);FC média (bpm);Fontes", csv);
        Assert.Contains("01/12/2026;12345;8,765;;;;Health Connect · Samsung Health, Digitado", csv);

        var parsed = ActivityImportService.Parse(csv, Day.AddDays(1));
        Assert.Equal(
        [
            (Day, DailyMetric.Steps, 12345m), (Day, DailyMetric.Distance, 8765m), (Day.AddDays(1), DailyMetric.AverageHeartRate, 71m)
        ], parsed.Values);
    }

    [Fact]
    public void Sync_periods_are_split_in_blocks_from_the_most_recent()
    {
        var chunks = HealthSyncService.Chunks(Day, Day.AddDays(64));
        Assert.Equal(
        [
            (Day.AddDays(35), Day.AddDays(64)), (Day.AddDays(5), Day.AddDays(34)), (Day, Day.AddDays(4))
        ], chunks);
        Assert.Equal([(Day, Day)], HealthSyncService.Chunks(Day, Day));
        Assert.Empty(HealthSyncService.Chunks(Day.AddDays(1), Day));
    }

    [Fact]
    public void Activity_texts_are_formatted_in_portuguese()
    {
        Assert.Equal("8.532 passos", ActivityText.Value(DailyMetric.Steps, 8532));
        Assert.Equal("1 passo", ActivityText.Steps(1));
        Assert.Equal("5,25 km", ActivityText.Value(DailyMetric.Distance, 5250));
        Assert.Equal("1.320 kcal", ActivityText.Value(DailyMetric.ActiveEnergy, 1320));
        Assert.Equal("58 bpm", ActivityText.Value(DailyMetric.RestingHeartRate, 58));
        Assert.Equal("passos, peso e frequência cardíaca",
            ActivityText.CategoryList(HealthDataCategory.HeartRate | HealthDataCategory.Steps | HealthDataCategory.Weight));
        Assert.Equal("Health Connect · Samsung Health", ActivityText.SourceLabel(DataSource.HealthConnect, "Samsung Health"));
        Assert.Equal("Digitado", ActivityText.SourceLabel(DataSource.Manual, null));
        Assert.Equal("2 novos, 1 removido", ActivityText.Changes(2, 0, 1, 0));
        Assert.Equal("nada mudou", ActivityText.Changes(0, 0, 0, 0));
        var item = new ActivitySessionItem(Guid.Empty, Day, new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 1, 10, 32, 0, DateTimeKind.Utc), ActivityKind.Running, null, 5200, 310, null, 148, null,
            DataSource.HealthConnect, "Strava", false, null);
        Assert.Equal("Corrida", ActivityText.Title(item));
        Assert.Equal("32min · 5,2 km · 310 kcal · 148 bpm de média", ActivityText.SessionDetails(item));
    }
}
