using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Analytics;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;
using Microsoft.EntityFrameworkCore;

namespace GymTrack.IntegrationTests;

public class BodyMeasurementTests
{
    // FakeClock: hoje é 05/12/2026, 12:00 no horário local (UTC−3).
    private static BodyEntryInput Entry(TestApp app, int daysAgo, int hour, decimal? kg, decimal? fat = null, int minute = 0) =>
        new(app.Clock.Today.AddDays(-daysAgo), new TimeOnly(hour, minute), kg, fat);

    [Fact]
    public async Task Manual_entries_are_saved_in_utc_listed_newest_first_corrected_and_deleted()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();

        var older = await body.SaveEntryAsync(null, Entry(app, 2, 7, 82.3m, 19.44m));
        var newer = await body.SaveEntryAsync(null, Entry(app, 0, 7, 81.9m, minute: 10));
        Assert.Equal([newer, older], (await body.ListEntriesAsync()).Select(e => e.Id));

        var entry = (await body.GetEntryAsync(older))!;
        Assert.Equal((app.Clock.Today.AddDays(-2), new TimeOnly(7, 0), 82.3m, 19.4m, DataSource.Manual, false),
            (entry.Date, entry.Time, entry.WeightKg, entry.BodyFatPercent, entry.Source, entry.IsSample)); // gordura com 1 casa

        Assert.Equal(older, await body.SaveEntryAsync(older, Entry(app, 1, 6, 82m, null, minute: 45)));
        await using (var db = app.CreateProfileDb())
        {
            var row = await db.BodyMeasurements.SingleAsync(m => m.Id == older);
            Assert.Equal(app.Clock.Today.AddDays(-1), row.MeasuredOn);
            Assert.Equal(new DateTime(2026, 12, 4, 9, 45, 0, DateTimeKind.Utc), row.MeasuredAt); // 06:45 local = 09:45 UTC
            Assert.Equal(DateTimeKind.Utc, row.MeasuredAt.Kind);
            Assert.Null(row.BodyFatPercent);
            Assert.Equal(app.ProfileId, row.ProfileId);
        }

        await body.DeleteEntryAsync(newer);
        Assert.Equal(older, Assert.Single(await body.ListEntriesAsync()).Id);
        await Assert.ThrowsAsync<NotFoundException>(() => body.DeleteEntryAsync(newer));
        await Assert.ThrowsAsync<NotFoundException>(() => body.SaveEntryAsync(newer, Entry(app, 0, 7, 80m)));
    }

    [Fact]
    public async Task Entries_are_validated_with_messages_in_the_profile_unit()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();

        async Task<IReadOnlyList<string>> ErrorsAsync(BodyEntryInput input) =>
            (await Assert.ThrowsAsync<ValidationException>(() => body.SaveEntryAsync(null, input))).Errors;

        Assert.Contains("Informe o peso.", await ErrorsAsync(Entry(app, 0, 7, null, 20m)));
        Assert.Contains("O peso deve ficar entre 20 e 400 kg.", await ErrorsAsync(Entry(app, 0, 7, 15m)));
        Assert.Contains("O peso deve ficar entre 20 e 400 kg.", await ErrorsAsync(Entry(app, 0, 7, 401m)));
        Assert.Contains("A gordura corporal deve ficar entre 2% e 75%.", await ErrorsAsync(Entry(app, 0, 7, 80m, 80m)));
        Assert.Contains("A data e a hora não podem estar no futuro.", await ErrorsAsync(Entry(app, 0, 13, 80m))); // agora são 12:00
        Assert.Contains("A data e a hora não podem estar no futuro.", await ErrorsAsync(Entry(app, -1, 7, 80m)));
        Assert.Contains("Informe uma data válida.", await ErrorsAsync(new BodyEntryInput(new DateOnly(1899, 12, 31), new TimeOnly(7, 0), 80m, null)));
        await body.SaveEntryAsync(null, Entry(app, 0, 12, 80m, minute: 3)); // relógio levemente adiantado é tolerado
        Assert.Single(await body.ListEntriesAsync());

        await app.Get<SettingsService>().UpdateAsync(s => s.WeightUnit = WeightUnit.Lb);
        Assert.Contains("O peso deve ficar entre 45 e 880 lb.", await ErrorsAsync(Entry(app, 0, 7, UnitConverter.ToKg(44m, WeightUnit.Lb))));
        var lb = await body.SaveEntryAsync(null, Entry(app, 0, 7, UnitConverter.ToKg(180.2m, WeightUnit.Lb)));
        var saved = (await body.GetEntryAsync(lb))!.WeightKg!.Value;
        Assert.Equal(81.7373m, saved); // gravado em kg, com 4 casas
        Assert.Equal(180.2m, UnitConverter.ToDisplay(saved, WeightUnit.Lb)); // e volta igual em lb
    }

    [Fact]
    public async Task Progress_uses_the_last_weighing_of_each_day_within_the_range()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        Assert.False((await body.GetProgressAsync(ProgressRange.Days30)).HasAny);

        await body.SaveEntryAsync(null, Entry(app, 40, 7, 84m, 22m));
        await body.SaveEntryAsync(null, Entry(app, 20, 21, 83.6m)); // à noite: vale esta no dia
        await body.SaveEntryAsync(null, Entry(app, 20, 7, 83m));
        await body.SaveEntryAsync(null, Entry(app, 10, 7, 82.5m, 20m));
        var latest = await body.SaveEntryAsync(null, Entry(app, 0, 7, 82.1m));
        var today = app.Clock.Today;

        var month = await body.GetProgressAsync(ProgressRange.Days30);
        Assert.Equal((today.AddDays(-29), today, 4, 5), (month.From, month.To, month.EntriesInRange, month.TotalEntries));
        Assert.Equal([new DailyValue(today.AddDays(-20), 83.6m), new DailyValue(today.AddDays(-10), 82.5m), new DailyValue(today, 82.1m)],
            month.Weights);
        Assert.Equal(new MetricSummary(-1.5m, 82.1m, 83.6m, 3), month.WeightSummary);
        Assert.Equal([new DailyValue(today.AddDays(-10), 20m)], month.BodyFat);
        Assert.Equal((latest, 82.1m), (month.LatestWeight!.Id, month.LatestWeight.WeightKg));
        Assert.Equal((today.AddDays(-10), 20m), (month.LatestBodyFat!.Date, month.LatestBodyFat.BodyFatPercent));
        Assert.Equal(BodyMeasurementService.RecentCount, month.Recent.Count); // os últimos de todo o histórico
        Assert.Equal(latest, month.Recent[0].Id);
        Assert.Equal([today, today.AddDays(-10), today.AddDays(-20), today.AddDays(-20), today.AddDays(-40)], month.Recent.Select(e => e.Date));
        Assert.Equal(new TimeOnly(21, 0), month.Recent[2].Time); // no mesmo dia, o mais recente primeiro

        var all = await body.GetProgressAsync(ProgressRange.All);
        Assert.Equal((today.AddDays(-40), 4, -1.9m), (all.From, all.Weights.Count, all.WeightSummary.Change));

        var week = await body.GetProgressAsync(ProgressRange.Days7);
        Assert.Equal(new MetricSummary(null, 82.1m, 82.1m, 1), week.WeightSummary); // um dia só: sem variação
        Assert.Empty(week.BodyFat);
        Assert.Equal(20m, week.LatestBodyFat!.BodyFatPercent); // o último valor vale fora do período
    }

    [Fact]
    public async Task Initial_weight_becomes_the_first_entry_of_the_new_profile_only()
    {
        await using var app = await TestApp.CreateAsync();
        var profiles = app.Get<ProfileService>();
        var body = app.Get<BodyMeasurementService>();
        var input = new ProfileInput("Com peso", null, BiologicalSex.NotInformed, 170m, BodyGoal.LoseFat);

        var errors = (await Assert.ThrowsAsync<ValidationException>(() => profiles.CreateAsync(input with { Name = " " }, 10m))).Errors;
        Assert.Equal(["Nome é obrigatório.", "O peso deve ficar entre 20 e 400 kg."], errors);
        await app.Get<SettingsService>().UpdateAsync(s => s.WeightUnit = WeightUnit.Lb); // o novo perfil herda a unidade
        errors = (await Assert.ThrowsAsync<ValidationException>(() => profiles.CreateAsync(input, 10m))).Errors;
        Assert.Equal(["O peso deve ficar entre 45 e 880 lb."], errors);
        Assert.Single(await profiles.ListAsync()); // nada foi criado

        var id = await profiles.CreateAsync(input, 70.25m);
        var withoutWeight = await profiles.CreateAsync(input with { Name = "Sem peso" });
        Assert.Empty(await body.ListEntriesAsync()); // o perfil ativo não ganhou o peso

        await app.SwitchToAsync(id);
        var first = Assert.Single(await body.ListEntriesAsync());
        Assert.Equal((app.Clock.Today, new TimeOnly(12, 0), 70.25m, DataSource.Manual), (first.Date, first.Time, first.WeightKg, first.Source));
        Assert.Equal(first.Id, (await body.GetLatestWeightAsync())!.Id);
        Assert.Equal(1, (await profiles.CountDataAsync(id)).BodyMeasurements);
        await app.SwitchToAsync(withoutWeight);
        Assert.Empty(await body.ListEntriesAsync());
    }

    [Fact]
    public async Task Entries_of_another_profile_cannot_be_read_changed_or_deleted()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        var a = app.ProfileId;
        var entryA = await body.SaveEntryAsync(null, Entry(app, 1, 7, 90m, 25m));
        var b = await app.CreateProfileAsync("B");
        await app.SwitchToAsync(b);

        Assert.Null(await body.GetEntryAsync(entryA));
        await Assert.ThrowsAsync<NotFoundException>(() => body.SaveEntryAsync(entryA, Entry(app, 1, 7, 60m)));
        await Assert.ThrowsAsync<NotFoundException>(() => body.DeleteEntryAsync(entryA));
        await using (var db = app.CreateProfileDb())
        {
            (await db.BodyMeasurements.IgnoreQueryFilters().SingleAsync(m => m.Id == entryA)).WeightKg = 1;
            Assert.Contains("outro perfil", (await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync())).Message);
        }

        await app.SwitchToAsync(a);
        var kept = (await body.GetEntryAsync(entryA))!;
        Assert.Equal((90m, 25m), (kept.WeightKg, kept.BodyFatPercent));
    }

    [Fact]
    public async Task Imported_entries_keep_their_source_cannot_be_edited_and_are_not_duplicated()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        var now = app.Clock.UtcNow;
        BodyMeasurement Imported(decimal kg) => new()
        {
            MeasuredAt = now.AddHours(-1),
            MeasuredOn = app.Clock.Today,
            WeightKg = kg,
            Source = DataSource.HealthConnect,
            ExternalId = "registro-1",
            Origin = "Balança da academia",
            CreatedAt = now,
            UpdatedAt = now
        };
        var imported = Imported(79.4m);
        await using (var db = app.CreateProfileDb())
        {
            db.BodyMeasurements.Add(imported);
            await db.SaveChangesAsync();
        }
        await using (var db = app.CreateProfileDb())
        {
            db.BodyMeasurements.Add(Imported(79.5m)); // o mesmo registro de origem outra vez
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        await Assert.ThrowsAsync<DomainException>(() => body.SaveEntryAsync(imported.Id, Entry(app, 0, 7, 80m)));
        var entry = Assert.Single(await body.ListEntriesAsync());
        Assert.Equal((DataSource.HealthConnect, "Balança da academia", 79.4m), (entry.Source, entry.Origin, entry.WeightKg));
        Assert.EndsWith(";Balança da academia;;;;", (await app.Get<CsvExportService>().BuildWeightCsvAsync()).Split(Environment.NewLine)[1]);

        // Da plataforma de saúde: acompanha a origem (apagado aqui, voltaria na próxima atualização).
        Assert.Contains("use o app de origem", (await Assert.ThrowsAsync<DomainException>(() => body.DeleteEntryAsync(imported.Id))).Message);
        Assert.Single(await body.ListEntriesAsync());

        // De arquivo: não se edita, mas pode ser excluído.
        var file = Imported(78.9m);
        file.Source = DataSource.FileImport;
        await using (var db = app.CreateProfileDb())
        {
            db.BodyMeasurements.Add(file);
            await db.SaveChangesAsync();
        }
        Assert.Contains("Você pode excluí-lo", (await Assert.ThrowsAsync<DomainException>(() => body.SaveEntryAsync(file.Id, Entry(app, 0, 7, 80m)))).Message);
        await body.DeleteEntryAsync(file.Id);
        Assert.Equal([imported.Id], (await body.ListEntriesAsync()).Select(e => e.Id));
    }

    [Fact]
    public async Task Database_refuses_measurements_without_values_or_out_of_range()
    {
        await using var app = await TestApp.CreateAsync();
        var now = app.Clock.UtcNow;
        foreach (var (kg, fat) in new (decimal?, decimal?)[] { (null, null), (0m, null), (1001m, null), (80m, 101m), (null, -1m) })
        {
            await using var db = app.CreateProfileDb();
            db.BodyMeasurements.Add(new BodyMeasurement
            {
                MeasuredAt = now, MeasuredOn = app.Clock.Today, WeightKg = kg, BodyFatPercent = fat, CreatedAt = now, UpdatedAt = now
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var db = app.CreateDb())
        {
            db.BodyMeasurements.Add(new BodyMeasurement { MeasuredAt = now, MeasuredOn = app.Clock.Today, WeightKg = 80m });
            Assert.Contains("Nenhum perfil ativo", (await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync())).Message);
        }
    }

    [Fact]
    public async Task Weight_csv_has_one_row_per_entry_in_local_time_and_kg()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        await body.SaveEntryAsync(null, Entry(app, 0, 6, 82.1m, minute: 50));
        await body.SaveEntryAsync(null, Entry(app, 1, 7, 82.35m, 18.4m, minute: 5) with { LeanMassKg = 67.2m, MuscleMassKg = 38.15m, Notes = "Em jejum; após dormir" });
        await app.Get<SettingsService>().UpdateAsync(s => s.WeightUnit = WeightUnit.Lb); // o CSV continua em kg

        var lines = (await app.Get<CsvExportService>().BuildWeightCsvAsync()).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
        [
            "Data;Hora;Peso (kg);Gordura corporal (%);Origem;Massa magra (kg);Massa de gordura (kg);Massa muscular (kg);Observações",
            "04/12/2026;07:05;82,35;18,4;Manual;67,2;;38,15;\"Em jejum; após dormir\"", // calculados (massa de gordura) não entram
            "05/12/2026;06:50;82,1;;Manual;;;;"
        ], lines);
    }

    [Fact]
    public async Task Sample_weights_come_with_the_sample_profile_and_leave_with_the_sample_data()
    {
        await using var app = await TestApp.CreateAsync();
        var samples = app.Get<SampleDataService>();
        var body = app.Get<BodyMeasurementService>();
        var main = app.ProfileId;
        var mine = await body.SaveEntryAsync(null, Entry(app, 3, 7, 75m));
        Assert.False(await samples.HasSampleDataAsync());

        var sample = await samples.LoadAsync();
        await app.SwitchToAsync(sample);
        var entries = await body.ListEntriesAsync();
        Assert.Equal(16, entries.Count); // segundas e quintas de 8 semanas
        Assert.All(entries, e => Assert.True(e.IsSample && e.Source == DataSource.Manual && e.Date < app.Clock.Today));
        Assert.Equal(4, entries.Count(e => e.BodyFatPercent is not null)); // a cada duas semanas
        Assert.All(entries, e => Assert.InRange(e.WeightKg!.Value, 81m, 84.5m));
        var progress = await body.GetProgressAsync(ProgressRange.Days90);
        Assert.True(progress.WeightSummary.Change < 0);

        // Exemplo antigo (de antes dos perfis) num perfil real também sai pelo mesmo botão.
        await app.SwitchToAsync(main);
        await using (var db = app.CreateProfileDb())
        {
            var now = app.Clock.UtcNow;
            db.BodyMeasurements.Add(new BodyMeasurement { MeasuredAt = now, MeasuredOn = app.Clock.Today, WeightKg = 70m, IsSample = true, CreatedAt = now, UpdatedAt = now });
            await db.SaveChangesAsync();
        }
        await samples.RemoveAsync();

        Assert.False(await samples.HasSampleDataAsync());
        Assert.Equal(mine, Assert.Single(await body.ListEntriesAsync()).Id);
        await using var all = app.CreateAllProfilesDb();
        Assert.False(await all.BodyMeasurements.IgnoreQueryFilters().AnyAsync(m => m.IsSample));
    }
}
