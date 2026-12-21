using GymTrack.Application.Abstractions;
using GymTrack.Application.Common;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Common;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Backup;
using GymTrack.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GymTrack.IntegrationTests;

/// <summary>GymTrack 2.0, fase 2: observações e composição do peso, tendência, medidas e fotos de evolução.</summary>
public class BodyEvolutionTests
{
    private static BodyEntryInput Entry(TestApp app, int daysAgo, decimal kg, decimal? fat = null) =>
        new(app.Clock.Today.AddDays(-daysAgo), new TimeOnly(7, 0), kg, fat);

    private static CircumferenceInput[] Values(params (CircumferenceSite Site, decimal? Cm)[] values) =>
        values.Select(v => new CircumferenceInput(v.Site, v.Cm)).ToArray();

    private static MemoryStream Image() => new([0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4]);

    [Fact]
    public async Task Sample_measurements_come_with_the_sample_profile_and_leave_with_the_sample_data()
    {
        await using var app = await TestApp.CreateAsync();
        var samples = app.Get<SampleDataService>();
        var service = app.Get<BodyCircumferenceService>();
        var main = app.ProfileId;
        await service.SaveDayAsync(app.Clock.Today.AddDays(-2), Values((CircumferenceSite.Waist, 80m)));
        Assert.False(await samples.HasSampleDataAsync());

        var sample = await samples.LoadAsync();
        await app.SwitchToAsync(sample);
        var overview = await service.GetOverviewAsync();
        Assert.Equal(3, overview.Days.Count); // hoje, 4 e 8 semanas atrás
        Assert.All(overview.Days, d => Assert.True(d.IsSample && d.Values.Count == 8));
        Assert.Equal(8, overview.Sites.Count(s => s.LatestCm is not null));
        Assert.True(overview.Sites.Single(s => s.Site == CircumferenceSite.Waist).ChangeFromFirst < 0);
        Assert.Empty(await app.Get<ProgressPhotoService>().ListAsync()); // não há fotos de exemplo

        // Medida de exemplo antiga num perfil real também sai pelo mesmo botão; a medida real fica.
        await app.SwitchToAsync(main);
        await using (var db = app.CreateProfileDb())
        {
            var now = app.Clock.UtcNow;
            db.BodyCircumferences.Add(new BodyCircumference
            {
                MeasuredOn = app.Clock.Today.AddDays(-1), Site = CircumferenceSite.Hips, ValueCm = 100m, IsSample = true, CreatedAt = now, UpdatedAt = now
            });
            await db.SaveChangesAsync();
        }
        Assert.True(await samples.HasSampleDataAsync());
        await samples.RemoveAsync();

        Assert.False(await samples.HasSampleDataAsync());
        var remaining = Assert.Single((await service.GetOverviewAsync()).Days);
        Assert.Equal(80m, remaining.Values[CircumferenceSite.Waist]);
        await using var all = app.CreateAllProfilesDb();
        Assert.False(await all.BodyCircumferences.IgnoreQueryFilters().AnyAsync(c => c.IsSample));
    }

    [Fact]
    public async Task Weight_entry_keeps_notes_and_composition_and_validates_it()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        var id = await body.SaveEntryAsync(null, Entry(app, 0, 80m, 20m) with
        {
            Notes = "  Em jejum, depois do treino  ",
            LeanMassKg = 64m,
            MuscleMassKg = 36.5m
        });

        var entry = (await body.GetEntryAsync(id))!;
        Assert.Equal(("Em jejum, depois do treino", 64m, (decimal?)null, 36.5m), (entry.Notes, entry.LeanMassKg, entry.FatMassKg, entry.MuscleMassKg));
        // A massa de gordura não foi informada: é calculada (80 × 20%) e marcada como calculada; as informadas não.
        var composition = entry.Composition;
        Assert.Equal(new(16m, true), composition.FatMassKg);
        Assert.Equal(new(64m, false), composition.LeanMassKg);
        Assert.Equal(new(36.5m, false), composition.MuscleMassKg);

        async Task<string> Error(BodyEntryInput input) =>
            Assert.Single((await Assert.ThrowsAsync<ValidationException>(() => body.SaveEntryAsync(null, input))).Errors);
        Assert.Equal("A massa magra não pode ser maior que o peso.", await Error(Entry(app, 0, 70m) with { LeanMassKg = 71m }));
        Assert.Equal("A massa muscular não pode ser maior que a massa magra.", await Error(Entry(app, 0, 70m) with { LeanMassKg = 50m, MuscleMassKg = 55m }));
        Assert.Equal("A massa magra somada à massa de gordura não pode passar do peso.", await Error(Entry(app, 0, 70m) with { LeanMassKg = 60m, FatMassKg = 12m }));
        Assert.Equal("Observações deve ter no máximo 500 caracteres.", await Error(Entry(app, 0, 70m) with { Notes = new string('x', 501) }));

        await app.Get<SettingsService>().UpdateAsync(s => s.WeightUnit = WeightUnit.Lb);
        Assert.Equal("A massa de gordura deve ficar entre 2 e 880 lb.", await Error(Entry(app, 0, 70m) with { FatMassKg = 0.5m }));

        // Correção: as observações e a composição podem ser apagadas.
        await body.SaveEntryAsync(id, Entry(app, 0, 80m));
        entry = (await body.GetEntryAsync(id))!;
        Assert.Equal((null, null, null, null, false), (entry.Notes, entry.LeanMassKg, entry.MuscleMassKg, entry.BodyFatPercent, entry.HasComposition));
    }

    [Fact]
    public async Task Progress_brings_the_trend_the_windows_the_previous_period_and_the_latest_composition()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        // 40 dias de pesagens diárias: de 90,0 kg caindo 0,1 kg por dia.
        for (var daysAgo = 39; daysAgo >= 0; daysAgo--)
            await body.SaveEntryAsync(null, Entry(app, daysAgo, 90m - 0.1m * (39 - daysAgo)));
        await body.SaveEntryAsync(null, Entry(app, 0, 86.1m, 25m) with { MuscleMassKg = 35m });

        var p = await body.GetProgressAsync(ProgressRange.Days30);
        var a = p.Analysis;
        Assert.Equal((90m, app.Clock.Today.AddDays(-39)), (a.Initial, a.InitialDate));
        Assert.Equal(86.1m, a.Current); // o último registro do dia vale
        Assert.Equal(-3.9m, a.TotalChange);
        Assert.Equal(86.4m, Math.Round(a.MovingAverage7!.Value, 2)); // (86,7 + … + 86,1) ÷ 7
        Assert.Equal(-0.7m, Math.Round(a.WeeklyChange!.Value, 2)); // 7 dias × −0,1
        Assert.True(a.Trend > a.Current, "a tendência fica acima numa queda contínua (suaviza)");
        Assert.NotNull(a.Windows.Single(w => w.Days == 30).Change);
        Assert.Null(a.Windows.Single(w => w.Days == 90).Change); // o histórico não cobre 90 dias

        Assert.Equal(30, p.TrendInRange.Count);
        Assert.All(p.TrendInRange, point => Assert.True(point.Date >= p.From));
        var comparison = Assert.IsType<Domain.Analytics.PeriodComparison>(p.Comparison);
        Assert.Equal((30, 10), (comparison.Current.Days, comparison.Previous.Days));
        Assert.True(comparison.AverageDifference < 0);

        var latest = Assert.IsType<BodyEntry>(p.LatestComposition);
        Assert.Equal((25m, 35m), (latest.BodyFatPercent, latest.MuscleMassKg));
        Assert.Equal(new(86.1m * 0.25m, true), latest.Composition.FatMassKg);

        // "Tudo" não tem período anterior para comparar.
        Assert.Null((await body.GetProgressAsync(ProgressRange.All)).Comparison);
    }

    [Fact]
    public async Task Circumferences_have_independent_history_per_site_and_can_be_corrected_moved_compared_and_deleted()
    {
        await using var app = await TestApp.CreateAsync();
        var main = app.ProfileId;
        var service = app.Get<BodyCircumferenceService>();
        var first = app.Clock.Today.AddDays(-14);
        var second = app.Clock.Today.AddDays(-7);
        await service.SaveDayAsync(first, Values((CircumferenceSite.Waist, 90.04m), (CircumferenceSite.LeftArm, 35m)));
        await service.SaveDayAsync(second, Values((CircumferenceSite.Waist, 88.5m), (CircumferenceSite.LeftArm, null)));

        var overview = await service.GetOverviewAsync();
        Assert.Equal([second, first], overview.Days.Select(d => d.Date));
        var waist = overview.Sites.Single(s => s.Site == CircumferenceSite.Waist);
        Assert.Equal((88.5m, second, -1.5m, -1.5m, 2), (waist.LatestCm, waist.LatestDate, waist.ChangeFromPrevious, waist.ChangeFromFirst, waist.Count));
        var arm = overview.Sites.Single(s => s.Site == CircumferenceSite.LeftArm);
        Assert.Equal((35m, first, (decimal?)null, 1), (arm.LatestCm, arm.LatestDate, arm.ChangeFromPrevious, arm.Count)); // um dia só: sem variação
        Assert.Equal(0, overview.Sites.Single(s => s.Site == CircumferenceSite.Neck).Count);

        var history = await service.GetSiteHistoryAsync(CircumferenceSite.Waist);
        Assert.Equal([(second, 88.5m, (decimal?)-1.5m), (first, 90m, null)], history.Select(h => (h.Date, h.ValueCm, h.ChangeFromPrevious)));

        // Corrigir o dia: campo vazio apaga a medida, campo novo cria.
        await service.SaveDayAsync(second, Values((CircumferenceSite.Waist, null), (CircumferenceSite.Hips, 101m)));
        var day = (await service.GetDayAsync(second))!;
        Assert.Equal([CircumferenceSite.Hips], day.Values.Keys);

        // Mudar o dia: as medidas acompanham; o dia de destino não pode já ter medidas digitadas.
        var conflict = await Assert.ThrowsAsync<DomainException>(() => service.SaveDayAsync(second, Values((CircumferenceSite.Waist, 90m)), first));
        Assert.Contains(Application.Text.Labels.Date(second), conflict.Message);
        var moved = app.Clock.Today.AddDays(-20);
        await service.SaveDayAsync(moved, Values((CircumferenceSite.Waist, 90m), (CircumferenceSite.LeftArm, 35m)), first);
        Assert.Null(await service.GetDayAsync(first));
        Assert.Equal(2, (await service.GetDayAsync(moved))!.Values.Count);

        var comparison = await service.CompareAsync(second, moved); // a mais antiga primeiro
        Assert.Equal((moved, second), (comparison.First, comparison.Second));
        Assert.Equal([CircumferenceSite.Waist, CircumferenceSite.Hips, CircumferenceSite.LeftArm], comparison.Lines.Select(l => l.Site));
        Assert.Null(comparison.Lines.Single(l => l.Site == CircumferenceSite.Hips).Difference);

        var errors = (await Assert.ThrowsAsync<ValidationException>(() => service.SaveDayAsync(second, Values((CircumferenceSite.Neck, 5m))))).Errors;
        Assert.Equal(["Pescoço: informe um valor entre 10 e 300 cm."], errors);
        Assert.Contains("Informe pelo menos uma medida.",
            (await Assert.ThrowsAsync<ValidationException>(() => service.SaveDayAsync(second, Values((CircumferenceSite.Neck, null))))).Errors);
        Assert.Contains("Informe uma data válida, que não esteja no futuro.",
            (await Assert.ThrowsAsync<ValidationException>(() => service.SaveDayAsync(app.Clock.Today.AddDays(1), Values((CircumferenceSite.Neck, 40m))))).Errors);

        // Outro perfil não vê as medidas.
        var other = await app.CreateProfileAsync("Outra pessoa");
        await app.SwitchToAsync(other);
        Assert.False((await service.GetOverviewAsync()).HasAny);
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteDayAsync(moved));

        await app.SwitchToAsync(main);
        await service.DeleteDayAsync(moved);
        Assert.Single((await service.GetOverviewAsync()).Days);
    }

    [Fact]
    public async Task Progress_photos_are_imported_listed_compared_and_deleted_with_their_files()
    {
        await using var app = await TestApp.CreateAsync();
        var photos = app.Get<ProgressPhotoService>();
        var media = app.Get<IMediaStorage>();
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, Entry(app, 32, 84m));
        await app.Get<BodyMeasurementService>().SaveEntryAsync(null, Entry(app, 2, 81.5m));

        var before = await photos.AddAsync(Image(), ".png", new(app.Clock.Today.AddDays(-30), PhotoCategory.Front, "Início"));
        var after = await photos.AddAsync(Image(), ".png", new(app.Clock.Today, PhotoCategory.Front, null));
        var side = await photos.AddAsync(Image(), ".jpg", new(app.Clock.Today.AddDays(-10), PhotoCategory.Side, null));

        var list = await photos.ListAsync();
        Assert.Equal([after, side, before], list.Select(p => p.Id)); // mais recente primeiro
        Assert.All(list, p => Assert.True(media.Exists(p.FilePath)));
        Assert.Equal([side], (await photos.ListAsync(PhotoCategory.Side)).Select(p => p.Id));
        // Peso do dia: a pesagem do dia ou de até 7 dias antes.
        Assert.Equal((84m, 81.5m, (decimal?)null), (list[2].WeightKg, list[0].WeightKg, list[1].WeightKg));

        var comparison = await photos.CompareAsync(after, before);
        Assert.Equal((before, after, 30, -2.5m), (comparison.Before.Id, comparison.After.Id, comparison.DaysBetween, comparison.WeightChangeKg));
        Assert.Equal((before, after), ProgressPhotoService.SuggestComparison(list));
        await Assert.ThrowsAsync<DomainException>(() => photos.CompareAsync(after, after));

        await photos.UpdateAsync(side, new(app.Clock.Today.AddDays(-9), PhotoCategory.Back, "  costas  "));
        var updated = (await photos.GetAsync(side))!;
        Assert.Equal((PhotoCategory.Back, "costas", app.Clock.Today.AddDays(-9)), (updated.Category, updated.Notes, updated.TakenOn));
        Assert.Contains("Informe uma data válida, que não esteja no futuro.",
            (await Assert.ThrowsAsync<ValidationException>(() => photos.UpdateAsync(side, new(app.Clock.Today.AddDays(1), PhotoCategory.Back, null)))).Errors);
        // Formato não suportado: nada é gravado.
        await Assert.ThrowsAsync<ValidationException>(() => photos.AddAsync(Image(), ".exe", new(app.Clock.Today, PhotoCategory.Front, null)));
        Assert.Equal(3, (await photos.ListAsync()).Count);

        await photos.DeleteAsync(side);
        Assert.False(media.Exists(updated.FilePath));
        Assert.Equal(2, (await photos.ListAsync()).Count);

        // Excluir o perfil apaga as fotos e os arquivos dele, e só os dele.
        var keep = (await photos.GetAsync(before))!.FilePath;
        var guest = await app.CreateProfileAsync("Convidado");
        await app.SwitchToAsync(guest);
        Assert.Empty(await photos.ListAsync());
        var guestPhoto = await photos.AddAsync(Image(), ".png", new(app.Clock.Today, PhotoCategory.Front, null));
        var guestFile = (await photos.GetAsync(guestPhoto))!.FilePath;
        Assert.Equal(1, (await app.Get<ProfileService>().CountDataAsync(guest)).ProgressPhotos);
        await app.Get<ProfileService>().DeleteAsync(guest, "Convidado", null);
        Assert.False(media.Exists(guestFile));
        Assert.True(media.Exists(keep));
        await using var db = app.CreateAllProfilesDb();
        Assert.False(await db.ProgressPhotos.IgnoreQueryFilters().AnyAsync(p => p.ProfileId == guest));
    }

    [Fact]
    public async Task Backup_round_trips_measurements_photos_composition_and_refuses_inconsistent_rows()
    {
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        var circumferences = app.Get<BodyCircumferenceService>();
        var photos = app.Get<ProgressPhotoService>();
        await body.SaveEntryAsync(null, Entry(app, 1, 80m, 18m) with { Notes = "Balança nova", LeanMassKg = 65.6m, MuscleMassKg = 37m });
        await circumferences.SaveDayAsync(app.Clock.Today, Values((CircumferenceSite.Waist, 84m), (CircumferenceSite.RightCalf, 38.5m)));
        var photo = await photos.AddAsync(Image(), ".png", new(app.Clock.Today, PhotoCategory.Back, "Costas"));
        var file = (await photos.GetAsync(photo))!.FilePath;

        var backup = app.Get<IBackupService>();
        var path = await backup.CreateBackupAsync(Path.Combine(app.Root, "export"));
        var info = await backup.InspectAsync(path);
        Assert.Equal((BackupService.CurrentFormatVersion, 1, 1), (info.FormatVersion, info.MeasurementDays, info.ProgressPhotos));

        await photos.DeleteAsync(photo);
        await circumferences.DeleteDayAsync(app.Clock.Today);
        Assert.False(app.Get<IMediaStorage>().Exists(file));

        await backup.RestoreAsync(path);
        await app.EnterProfileAsync();
        var restored = Assert.Single(await photos.ListAsync());
        Assert.Equal((PhotoCategory.Back, "Costas", file), (restored.Category, restored.Notes, restored.FilePath));
        Assert.True(app.Get<IMediaStorage>().Exists(file));
        Assert.Equal(2, (await circumferences.GetDayAsync(app.Clock.Today))!.Values.Count);
        var entry = Assert.Single(await body.ListEntriesAsync());
        Assert.Equal(("Balança nova", 65.6m, 37m), (entry.Notes, entry.LeanMassKg, entry.MuscleMassKg));

        var profile = app.ProfileId;
        BackupData Data(Action<BackupData> change)
        {
            var data = new BackupData { Profiles = [new() { Id = profile, Name = "P" }] };
            change(data);
            return data;
        }
        string Error(BackupData data) => Assert.Throws<BackupValidationException>(() => BackupService.ValidateIntegrity(data)).Message;
        BodyCircumference Waist(DateOnly day) => new() { ProfileId = profile, MeasuredOn = day, Site = CircumferenceSite.Waist, ValueCm = 80m };
        Assert.Contains("medida corporal inválida", Error(Data(d => d.BodyCircumferences = [new() { ProfileId = profile, Site = (CircumferenceSite)99, ValueCm = 80m }])));
        Assert.Contains("medida corporal em duplicidade", Error(Data(d => d.BodyCircumferences = [Waist(app.Clock.Today), Waist(app.Clock.Today)])));
        Assert.Contains("foto de evolução inválida", Error(Data(d => d.ProgressPhotos = [new() { ProfileId = profile, Category = PhotoCategory.Front, FilePath = "../fora.png" }])));
        Assert.Contains("registro sem perfil", Error(Data(d => d.ProgressPhotos = [new() { ProfileId = Guid.NewGuid(), Category = PhotoCategory.Front, FilePath = "user/x.png" }])));
        Assert.Contains("medição corporal inválida", Error(Data(d => d.BodyMeasurements = [new() { ProfileId = profile, LeanMassKg = -1 }])));
    }

    [Fact]
    public async Task Body_evolution_migration_rebuilds_the_weight_table_without_losing_rows()
    {
        const string previous = "20261220084147_AddProfileDetails";
        await using var app = await TestApp.CreateAsync();
        var body = app.Get<BodyMeasurementService>();
        await body.SaveEntryAsync(null, Entry(app, 3, 81.25m, 19.5m));
        await body.SaveEntryAsync(null, Entry(app, 1, 80.75m));
        var other = await app.CreateProfileAsync("Outra pessoa");
        await app.SwitchToAsync(other);
        await body.SaveEntryAsync(null, Entry(app, 2, 65m));

        // Volta o banco para antes da fase 2 (como um aparelho com a versão anterior) …
        await using (var db = app.CreateDb())
            await db.GetService<IMigrator>().MigrateAsync(previous);
        var file = Path.Combine(app.Root, "data", "gymtrack.db3");
        using (var c = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            c.Open();
            using var command = c.CreateCommand();
            command.CommandText = """SELECT COUNT(*) FROM pragma_table_info('BodyMeasurements') WHERE name = 'Notes'""";
            Assert.Equal(0L, command.ExecuteScalar());
        }

        // … e a abertura do app atualiza com cópia de segurança e verificação de contagem de linhas.
        await app.Get<DatabaseInitializer>().InitializeAsync();
        await using (var db = app.CreateAllProfilesDb())
        {
            Assert.Equal(db.Database.GetMigrations().Last(), (await db.Database.GetAppliedMigrationsAsync()).Last());
            var rows = await db.BodyMeasurements.IgnoreQueryFilters().OrderBy(m => m.MeasuredAt).ToListAsync();
            Assert.Equal([(81.25m, (decimal?)19.5m), (65m, null), (80.75m, null)], rows.Select(r => (r.WeightKg!.Value, r.BodyFatPercent)));
            Assert.All(rows, r => Assert.Null(r.Notes));
            Assert.Equal(2, rows.Count(r => r.ProfileId != other));
        }
        Assert.Single(await body.ListEntriesAsync());
    }
}
