using GymTrack.Application.Common;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;

namespace GymTrack.UnitTests;

public class BodyMetricsTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static BodyReading Reading(int day, int hour, decimal? kg, decimal? fat = null) =>
        new(Day.AddDays(day), new DateTime(2026, 12, 1, hour, 0, 0, DateTimeKind.Utc).AddDays(day), kg, fat);

    [Fact]
    public void Daily_series_keeps_the_last_reading_of_each_day_and_skips_days_without_the_metric()
    {
        BodyReading[] readings =
        [
            Reading(2, 21, 80.4m),
            Reading(0, 7, 81m, 20m),
            Reading(2, 7, 80m, 19.5m), // a da noite vale para o peso; a gordura só existe de manhã
            Reading(1, 7, null, 19.8m)
        ];

        Assert.Equal([new DailyValue(Day, 81m), new DailyValue(Day.AddDays(2), 80.4m)], BodyMetrics.DailyLast(readings, r => r.WeightKg));
        Assert.Equal([new DailyValue(Day, 20m), new DailyValue(Day.AddDays(1), 19.8m), new DailyValue(Day.AddDays(2), 19.5m)],
            BodyMetrics.DailyLast(readings, r => r.BodyFatPercent));
        Assert.Empty(BodyMetrics.DailyLast([], r => r.WeightKg));
    }

    [Fact]
    public void Same_instant_on_the_same_day_keeps_the_last_one_listed()
    {
        BodyReading[] readings = [Reading(0, 7, 80m), Reading(0, 7, 80.6m)];
        Assert.Equal(80.6m, Assert.Single(BodyMetrics.DailyLast(readings, r => r.WeightKg)).Value);
    }

    [Fact]
    public void Summary_needs_two_days_for_a_change()
    {
        Assert.Equal(MetricSummary.Empty, BodyMetrics.Summarize([]));
        Assert.Equal(new MetricSummary(null, 80m, 80m, 1), BodyMetrics.Summarize([new DailyValue(Day, 80m)]));
        DailyValue[] series = [new(Day.AddDays(3), 79.2m), new(Day, 80.5m), new(Day.AddDays(1), 81m)];
        Assert.Equal(new MetricSummary(-1.3m, 79.2m, 81m, 3), BodyMetrics.Summarize(series)); // último dia menos o primeiro
    }

    [Fact]
    public void Weight_limits_are_round_numbers_in_each_unit()
    {
        Assert.Equal((20m, 400m), BodyMeasurementService.WeightLimits(WeightUnit.Kg));
        Assert.Equal((45m, 880m), BodyMeasurementService.WeightLimits(WeightUnit.Lb));
        var validator = new Validator();
        BodyMeasurementService.ValidateWeight(validator, null, WeightUnit.Kg, required: false); // opcional: vazio vale
        validator.ThrowIfInvalid();
    }

    [Fact]
    public void Labels_describe_weight_changes_percentages_and_sources()
    {
        Assert.Equal("-1,5 kg", Labels.SignedWeight(-1.5m, WeightUnit.Kg));
        Assert.Equal("+2,2 lb", Labels.SignedWeight(1m, WeightUnit.Lb));
        Assert.Equal("0 kg", Labels.SignedWeight(0m, WeightUnit.Kg));
        Assert.Equal("18,5%", Labels.Percent(18.5m));
        Assert.Equal("20%", Labels.Percent(20m));
        Assert.Equal("Manual", Labels.Source(DataSource.Manual));
        Assert.Equal("Arquivo", Labels.Source(DataSource.FileImport));
        // A origem identifica a fonte real do registro importado (pedido do GymTrack 2.0).
        Assert.Equal("Health Connect", Labels.Source(DataSource.HealthConnect));
        Assert.Equal("Apple Saúde", Labels.Source(DataSource.HealthKit));
        Assert.Equal("Samsung Health", Labels.Source(DataSource.SamsungHealth));
    }
}
