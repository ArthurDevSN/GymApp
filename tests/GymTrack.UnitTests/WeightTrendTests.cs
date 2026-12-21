using GymTrack.Application.Text;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Enums;

namespace GymTrack.UnitTests;

public class WeightTrendTests
{
    private static readonly DateOnly Day0 = new(2026, 1, 1);

    private static List<DailyValue> Series(params (int Day, decimal Kg)[] values) =>
        values.Select(v => new DailyValue(Day0.AddDays(v.Day), v.Kg)).ToList();

    [Fact]
    public void Trend_starts_at_the_first_weight_and_moves_ten_percent_a_day()
    {
        var points = WeightTrend.Points(Series((0, 80m), (1, 81m), (2, 81m)));
        Assert.Equal(80m, points[0].Trend);
        Assert.Equal(80.1m, points[1].Trend);
        Assert.Equal(80.19m, Math.Round(points[2].Trend, 4));
    }

    [Fact]
    public void Trend_accounts_for_the_days_between_weighings()
    {
        // Uma semana sem pesar: a nova pesagem move a tendência 1 − 0,9⁷ ≈ 52% da distância.
        var factor = WeightTrend.StepFactor(7);
        Assert.Equal(0.5217m, Math.Round(factor, 4));
        var points = WeightTrend.Points(Series((0, 80m), (7, 82m)));
        Assert.Equal(Math.Round(80m + 2m * factor, 6), Math.Round(points[1].Trend, 6));
        Assert.Equal(0.1m, WeightTrend.StepFactor(1));
    }

    [Fact]
    public void Moving_average_uses_the_weighings_of_the_last_seven_calendar_days()
    {
        var points = WeightTrend.Points(Series((0, 80m), (3, 82m), (6, 84m), (7, 86m), (13, 70m)));
        Assert.Equal(80m, points[0].MovingAverage);
        Assert.Equal(82m, points[2].MovingAverage);                     // dias 0, 3 e 6
        Assert.Equal(84m, points[3].MovingAverage);                     // dia 0 saiu da janela: 3, 6 e 7
        Assert.Equal(78m, points[4].MovingAverage);                     // dias 7 e 13
    }

    [Fact]
    public void Analysis_reports_initial_current_total_weekly_change_and_windows()
    {
        var today = Day0.AddDays(40);
        var daily = Enumerable.Range(0, 41).Select(d => new DailyValue(Day0.AddDays(d), 90m - 0.1m * d)).ToList();
        var a = WeightTrend.Analyze(daily, today);

        Assert.Equal((90m, Day0, 86m, today), (a.Initial, a.InitialDate, a.Current, a.CurrentDate));
        Assert.Equal(-4m, a.TotalChange);
        Assert.Equal(86.3m, a.MovingAverage7);
        Assert.Equal(-0.7m, a.WeeklyChange);
        Assert.True(a.Windows.Single(w => w.Days == 30).Change < 0);
        Assert.Null(a.Windows.Single(w => w.Days == 90).Change);
        Assert.Equal(41, a.Points.Count);
    }

    [Fact]
    public void Single_weighing_has_no_change_and_empty_history_has_nothing()
    {
        var single = WeightTrend.Analyze(Series((0, 75m)), Day0);
        Assert.Equal((75m, 75m, (decimal?)null, (decimal?)null), (single.Current, single.Trend, single.TotalChange, single.WeeklyChange));

        var empty = WeightTrend.Analyze([], Day0);
        Assert.Null(empty.Current);
        Assert.All(empty.Windows, w => Assert.Null(w.Change));
        Assert.Equal(WeightTrend.WindowDays, empty.Windows.Select(w => w.Days));
    }

    [Fact]
    public void Weighings_after_the_reference_day_are_ignored()
    {
        var a = WeightTrend.Analyze(Series((0, 80m), (5, 79m)), Day0.AddDays(2));
        Assert.Equal((80m, 1), (a.Current, a.Points.Count));
    }

    [Fact]
    public void Previous_period_has_the_same_length_and_ends_the_day_before()
    {
        var daily = Series((0, 82m), (5, 81m), (10, 80m), (12, 79m));
        var c = WeightTrend.CompareWithPrevious(daily, Day0.AddDays(10), Day0.AddDays(14));
        Assert.Equal((Day0.AddDays(5), Day0.AddDays(9)), (c.Previous.From, c.Previous.To));
        Assert.Equal((2, 79.5m, -1m), (c.Current.Days, c.Current.Average, c.Current.Change));
        Assert.Equal((1, 81m, (decimal?)null), (c.Previous.Days, c.Previous.Average, c.Previous.Change));
        Assert.Equal(-1.5m, c.AverageDifference);

        var noPrevious = WeightTrend.CompareWithPrevious(daily, Day0, Day0.AddDays(4));
        Assert.Null(noPrevious.AverageDifference);
    }

    [Fact]
    public void Composition_calculates_only_from_values_of_the_same_entry_and_marks_them()
    {
        var fromFat = BodyComposition.Resolve(80m, 25m, null, null, null);
        Assert.Equal(new(20m, true), fromFat.FatMassKg);
        Assert.Equal(new(60m, true), fromFat.LeanMassKg);
        Assert.Equal(new(25m, false), fromFat.BodyFatPercent);
        Assert.Null(fromFat.MuscleMassKg); // nunca estimada

        var fromLean = BodyComposition.Resolve(80m, null, null, 62m, 34m);
        Assert.Equal(new(18m, true), fromLean.FatMassKg);
        Assert.Equal(new(22.5m, true), fromLean.BodyFatPercent);
        Assert.Equal(new(34m, false), fromLean.MuscleMassKg);

        var measured = BodyComposition.Resolve(80m, 24m, 19m, 61m, null); // aparelho informou tudo: nada é recalculado
        Assert.Equal((false, false, false), (measured.BodyFatPercent!.IsCalculated, measured.FatMassKg!.IsCalculated, measured.LeanMassKg!.IsCalculated));

        var withoutWeight = BodyComposition.Resolve(null, 20m, null, null, null);
        Assert.Equal((true, false), (withoutWeight.HasAny, withoutWeight.FatMassKg is not null));
        Assert.False(BodyComposition.Resolve(80m, null, null, null, null).HasAny);
    }

    [Fact]
    public void Labels_for_sites_photos_and_spans_are_in_portuguese()
    {
        Assert.Equal("Panturrilha esquerda", Labels.Site(CircumferenceSite.LeftCalf));
        Assert.Equal("Abdômen", Labels.Site(CircumferenceSite.Abdomen));
        Assert.Equal(12, Enum.GetValues<CircumferenceSite>().Select(Labels.Site).Distinct().Count());
        Assert.Equal(["Frente", "Lado", "Costas"], Labels.PhotoCategoryChoices.Select(Labels.PhotoCategoryName));
        Assert.Equal("-1,5 cm", Labels.SignedCentimeters(-1.5m));
        Assert.Equal("82,5 cm", Labels.Centimeters(82.5m));
        Assert.Equal("+0,8 p.p.", Labels.SignedPoints(0.8m));
        Assert.Equal(["1 dia", "3 semanas", "4 meses", "2 anos"], new[] { 1, 21, 122, 730 }.Select(Labels.DaysSpan));
    }
}
