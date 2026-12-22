using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Domain.Enums;
using GymTrack.Infrastructure.Reports;

namespace GymTrack.IntegrationTests;

/// <summary>Fase 7: relatórios semanal, mensal e anual com o SQLite real (hoje é sábado, 05/12/2026).</summary>
public class ReportTests
{
    private static Task<TestApp> SeedAsync() => ReportSeed.CreateAsync();


    [Fact]
    public async Task Monthly_report_compares_the_partial_month_with_the_same_days_of_the_previous_one()
    {
        await using var app = await SeedAsync();
        var report = await app.Get<ReportService>().BuildAsync(ReportPeriod.Month);

        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5)), (report.Range.Start, report.Range.Through));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 5)), (report.Previous.Start, report.Previous.Through));
        Assert.True(report.HasData);
        Assert.Equal((true, false), (report.CanGoBack, report.CanGoForward));

        // Treino: 1 em dezembro contra os 2 de 1º a 5 de novembro (o de 20/11 fica fora do trecho comparado).
        var t = report.Training;
        Assert.Equal((1, 1, 3, 1425m), (t.Current.Sessions, t.Current.TrainingDays, t.Current.Sets, t.Current.VolumeKg));
        Assert.Equal((2, 2, 6), (t.Previous.Sessions, t.Previous.TrainingDays, t.Previous.Sets));
        Assert.Equal(50 * 60, t.Current.DurationSeconds);
        Assert.Equal(((int?)1, (int?)1), (t.WeeksWithTraining, t.Weeks));
        Assert.Equal([1, null, null, null, null], t.PerBucket.Select(b => b.Sessions)); // as semanas que ainda não chegaram ficam vazias
        Assert.Equal(3, Assert.Single(t.MuscleGroups).Sets);

        // Recordes de dezembro (carga, 1RM estimado e volume) e os de 1º a 5 de novembro (os de 04/11).
        Assert.Equal([RecordType.MaxWeight, RecordType.MaxEstimatedOneRepMax, RecordType.MaxSessionVolume], report.Records.All.Select(r => r.Type));
        Assert.Equal((47.5m, (decimal?)45m), (report.Records.All[0].Value, report.Records.All[0].PreviousValue));
        Assert.Equal(3, report.Records.PreviousCount);

        // Força: melhor 1RM estimado de dezembro contra o de novembro inteiro (45 kg × 10 = 60 kg).
        var strength = Assert.Single(report.Strength);
        Assert.Equal((63.33m, (decimal?)60m), (strength.Best, strength.PreviousBest));
        Assert.Equal(5.6m, strength.ChangePercent);

        // Atividade: média só dos dias com registro; a meta de passos foi atingida em 1 dos 2 dias.
        var a = report.Activity;
        Assert.Equal((2, (decimal?)7000m, (int?)1), (a.Steps.DaysWithData, a.Steps.Average, a.Steps.DaysGoalReached));
        Assert.Equal((decimal?)5000m, a.PreviousSteps.Average);
        Assert.Equal((1, 6200m), (a.Distance.DaysWithData, a.Distance.Total)); // 6,2 km gravados em metros
        Assert.Equal(0, a.PreviousDistance.DaysWithData);

        // Alimentação e água: médias dos dias registrados; proteína não informada fica desconhecida, não zero.
        Assert.Equal((1, (decimal?)260m), (report.Nutrition.Current.DaysWithEntries, report.Nutrition.Current.Average(Nutrient.Energy)));
        Assert.Null(report.Nutrition.Current.Average(Nutrient.Protein));
        Assert.Equal((decimal?)130m, report.Nutrition.Previous.Average(Nutrient.Energy));
        Assert.Equal(new WaterTotals(2, 1750, 1), report.Water.Current);
        Assert.Equal(new WaterTotals(0, null, 0), report.Water.Previous);

        // Corpo: pesagens de dezembro, tendência a partir da pesagem de novembro e a cintura comparada com a medida anterior.
        var b = report.Body;
        Assert.Equal((2, new DateOnly(2026, 12, 1), 80.5m, new DateOnly(2026, 12, 4), 80m),
            (b.Weighings, b.FirstWeight!.Date, b.FirstWeight.Value, b.LastWeight!.Date, b.LastWeight.Value));
        Assert.Equal(81m, b.TrendAtStart);
        Assert.True(b.TrendChange < 0);
        Assert.Equal((20m, 19.5m), (b.FirstBodyFat!.Value, b.LastBodyFat!.Value));
        var waist = Assert.Single(b.Measurements);
        Assert.Equal((CircumferenceSite.Waist, 83.5m, (decimal?)85m, (decimal?)-1.5m), (waist.Site, waist.Last.Value, waist.Reference?.Value, waist.Change));
    }

    [Fact]
    public async Task Report_document_and_csv_carry_the_same_numbers()
    {
        await using var app = await SeedAsync();
        var report = await app.Get<ReportService>().BuildAsync(ReportPeriod.Month);
        var doc = ReportText.Document(report);

        var training = doc.Sections.Single(s => s.Kind == ReportSectionKind.Training);
        Assert.Equal("1", training.Lines[0].Value);
        Assert.Equal("Anterior: 2 (-1)", training.Lines[0].Comparison);
        Assert.Equal("Treinos por semana", training.Chart!.Title);
        var nutrition = doc.Sections.Single(s => s.Kind == ReportSectionKind.Nutrition);
        Assert.Equal("Não informado", nutrition.Lines.Single(l => l.Label.StartsWith("Proteínas", StringComparison.Ordinal)).Value);
        var goals = doc.Sections.Single(s => s.Kind == ReportSectionKind.Goals);
        Assert.Equal("Atingida em 1 de 2 dias com registro", goals.Lines.Single(l => l.Label.StartsWith("Passos", StringComparison.Ordinal)).Value);
        var calories = goals.Lines.Single(l => l.Label.StartsWith("Calorias", StringComparison.Ordinal));
        Assert.Equal(("Calorias (meta de 800 kcal)", "Perto da meta em 0 de 1 dia com registro"), (calories.Label, calories.Value)); // 260 kcal: longe dos 10%
        Assert.Equal("Anterior: sem registro", goals.Lines.Single(l => l.Label.StartsWith("Água", StringComparison.Ordinal)).Comparison);

        var csv = ReportCsv.Build(report).Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Contains("Treinos;Treinos;1;2;treinos;1 · Anterior: 2 (-1)", csv);
        Assert.Contains(csv, l => l.StartsWith("Treinos;Volume;1425;", StringComparison.Ordinal));
        Assert.Contains(csv, l => l.StartsWith("Evolução de força;Supino reto com barra;63,33;60;kg;", StringComparison.Ordinal));
        Assert.Contains(csv, l => l.StartsWith("Alimentação;Proteínas por dia (média);;;g por dia;", StringComparison.Ordinal)); // vazio, não zero
        Assert.Contains(csv, l => l.StartsWith("Água;Água por dia (média);1750;;ml por dia;", StringComparison.Ordinal));
        Assert.Contains(csv, l => l.StartsWith("Corpo e medidas;Cintura;83,5;85;cm;", StringComparison.Ordinal));
        Assert.Contains(csv, l => l.StartsWith("Treinos por semana;07/12 a 13/12;;;treinos;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Weekly_and_yearly_reports_use_the_profile_week_and_months()
    {
        await using var app = await SeedAsync();
        var reports = app.Get<ReportService>();

        var week = await reports.BuildAsync(ReportPeriod.Week);
        Assert.Equal((new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6)), (week.Range.Start, week.Range.End));
        Assert.Equal(7, week.Training.PerBucket.Count);
        Assert.Null(week.Training.WeeksWithTraining);
        Assert.Equal((1, 0), (week.Training.Current.Sessions, week.Training.Previous.Sessions));

        await app.Get<SettingsService>().UpdateAsync(s => s.FirstDayOfWeek = DayOfWeek.Sunday);
        var sundayWeek = await reports.BuildAsync(ReportPeriod.Week);
        Assert.Equal((new DateOnly(2026, 11, 29), new DateOnly(2026, 12, 5), false), (sundayWeek.Range.Start, sundayWeek.Range.End, sundayWeek.Range.IsPartial));

        var year = await reports.BuildAsync(ReportPeriod.Year);
        Assert.Equal(12, year.Training.PerBucket.Count);
        Assert.Equal((int?)3, year.Training.PerBucket[10].Sessions); // novembro
        Assert.Equal((int?)1, year.Training.PerBucket[11].Sessions);
        Assert.Equal((int?)0, year.Training.PerBucket[0].Sessions); // janeiro passou sem treino: zero de verdade
        Assert.Equal(0, year.Training.Previous.Sessions);
        // 04/11, 20/11 e 02/12 superaram carga, 1RM e volume: conta um por exercício e tipo (o último, a melhor marca do ano).
        Assert.Equal(3, year.Records.Count);
        Assert.All(year.Records.All, r => Assert.Equal(new DateOnly(2026, 12, 2), r.Date));
    }

    [Fact]
    public async Task Navigating_back_shows_the_finished_previous_month_and_other_profiles_stay_out()
    {
        await using var app = await SeedAsync();
        var reports = app.Get<ReportService>();

        var november = await reports.BuildAsync(ReportPeriod.Month, new DateOnly(2026, 11, 30));
        Assert.False(november.Range.IsPartial);
        Assert.True(november.CanGoForward);
        Assert.Equal(3, november.Training.Current.Sessions);
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)), (november.Previous.Start, november.Previous.Through));
        Assert.Null(november.Strength[0].PreviousBest); // nada em outubro para comparar
        Assert.Equal("Sem esse exercício no período anterior",
            ReportText.Document(november).Sections.Single(s => s.Kind == ReportSectionKind.Strength).Lines[0].Comparison);

        var other = await app.CreateProfileAsync("Convidado");
        await app.SwitchToAsync(other);
        var empty = await reports.BuildAsync(ReportPeriod.Month);
        Assert.False(empty.HasData);
        Assert.Equal("Convidado", empty.ProfileName);
        Assert.Equal(0, empty.Training.Current.Sessions);
        Assert.All(ReportText.Document(empty).Sections, s => Assert.True(s.IsEmpty));
    }
}

/// <summary>PDF dos relatórios: gerado no aparelho a partir do mesmo documento da tela, sem nada externo.</summary>
public class ReportPdfTests
{
    [Fact]
    public async Task Pdf_is_well_formed_with_embedded_fonts_text_and_tags()
    {
        await using var app = await ReportSeed.CreateAsync();
        var report = await app.Get<ReportService>().BuildAsync(ReportPeriod.Month);
        var document = ReportText.Document(report, allRecords: true);
        var pdf = await app.Get<IReportPdfRenderer>().RenderAsync(document);

        var output = Environment.GetEnvironmentVariable("GYMTRACK_PDF_OUT");
        if (!string.IsNullOrEmpty(output)) await File.WriteAllBytesAsync(output, pdf);

        var raw = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF-1.7", raw, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF\n", raw, StringComparison.Ordinal);
        Assert.InRange(pdf.Length, 10_000, 400_000);

        // Tabela de referências: cada entrada aponta para o início do objeto certo.
        var startXref = int.Parse(Regex.Match(raw, @"startxref\n(\d+)\n%%EOF").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n0 ", raw[startXref..], StringComparison.Ordinal);
        var entries = Regex.Matches(raw[startXref..], @"(\d{10}) 00000 n ").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        Assert.NotEmpty(entries);
        for (var i = 0; i < entries.Count; i++) Assert.StartsWith($"{i + 1} 0 obj\n", raw[entries[i]..], StringComparison.Ordinal);

        // Documento marcado em português, com título exibido e fontes embutidas em subconjunto.
        Assert.Contains($"/Lang {Hex("pt-BR")}", raw, StringComparison.Ordinal);
        Assert.Contains($"/Title {Hex(document.Title)}", raw, StringComparison.Ordinal);
        Assert.Contains("/MarkInfo << /Marked true >>", raw, StringComparison.Ordinal);
        Assert.Contains("/DisplayDocTitle true", raw, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Matches(raw, @"/Subtype /CIDFontType2 /BaseFont /[A-Z]{6}\+Inter-").Count);
        Assert.Equal(3, Regex.Matches(raw, "/FontFile2 ").Count);
        Assert.DoesNotContain("http", raw, StringComparison.OrdinalIgnoreCase);

        // Gráfico como figura com descrição; títulos e parágrafos na estrutura.
        var chart = document.Sections.Single(s => s.Kind == ReportSectionKind.Training).Chart!;
        Assert.Contains($"/S /Figure /P ", raw, StringComparison.Ordinal);
        Assert.Contains($"/Alt {Hex(chart.Description)}", raw, StringComparison.Ordinal);
        Assert.Contains("/S /H1 ", raw, StringComparison.Ordinal);
        Assert.Equal(document.Sections.Count, Regex.Matches(raw, "/S /H2 ").Count);

        // Conteúdo das páginas e mapas para Unicode: o texto do relatório está no arquivo (copiável e pesquisável).
        var streams = Regex.Matches(raw, @"<< /Length (\d+) /Filter /FlateDecode[^>]*>>\nstream\n")
            .Select(m => Inflate(pdf, m.Index + m.Length, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)))
            .ToList();
        var contents = streams.Where(s => s.Contains(" BDC", StringComparison.Ordinal)).ToList();
        Assert.True(contents.Count >= 2, "o relatório de teste ocupa mais de uma página");
        Assert.All(contents, c => Assert.Contains("/Artifact BMC", c, StringComparison.Ordinal));
        Assert.Contains("/H1 <</MCID 0>> BDC", contents[0], StringComparison.Ordinal);
        var unicode = new Dictionary<string, string>();
        foreach (var map in streams.Where(s => s.Contains("beginbfchar", StringComparison.Ordinal)))
            foreach (Match m in Regex.Matches(map, @"<([0-9A-F]{4})> <([0-9A-F]+)>"))
                unicode[$"{m.Groups[1].Value}"] = Encoding.BigEndianUnicode.GetString(Convert.FromHexString(m.Groups[2].Value));
        var text = string.Concat(contents.SelectMany(c => Regex.Matches(c, @"<([0-9A-F]+)> Tj")
            .Select(m => string.Concat(m.Groups[1].Value.Chunk(4).Select(g => unicode.GetValueOrDefault(new string(g), "?"))) + "\n")));
        Assert.Contains(document.Title, text, StringComparison.Ordinal);
        Assert.Contains("Supino reto com barra · Maior 1RM estimado", text, StringComparison.Ordinal);
        Assert.Contains("Parcial: até 05/12/2026 (5 de 31 dias)", text, StringComparison.Ordinal);
        Assert.Contains("Página 1 de ", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Font_subset_keeps_glyph_ids_components_and_checksums()
    {
        var font = LoadInter();
        var a = font.GlyphFor('a');
        var aTilde = font.GlyphFor('ã');
        Assert.NotEqual(0, a);
        Assert.NotEqual(0, aTilde);

        var bytes = font.Subset([aTilde]);
        var subset = TrueTypeFont.Load(new MemoryStream(bytes));
        Assert.Equal(font.GlyphCount, subset.GlyphCount);
        Assert.Equal(aTilde, subset.GlyphFor('ã'));
        Assert.Equal(font.Advance(aTilde), subset.Advance(aTilde));
        Assert.True(bytes.Length < 40_000, $"subconjunto com {bytes.Length} bytes");

        // "ã" é composto ("a" + til): o componente fica; uma letra não usada fica vazia.
        var glyphs = GlyphLengths(bytes);
        Assert.True(glyphs[aTilde] > 0);
        Assert.True(glyphs[a] > 0);
        Assert.Equal(0, glyphs[font.GlyphFor('z')]);

        // Soma de verificação do arquivo inteiro (ajustada no "head").
        uint sum = 0;
        for (var i = 0; i < bytes.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(i)));
        Assert.Equal(0xB1B0AFBAu, sum);
    }

    [Fact]
    public async Task Pdf_of_a_period_without_data_has_one_page_with_the_empty_texts()
    {
        await using var app = await TestApp.CreateAsync();
        var report = await app.Get<ReportService>().BuildAsync(ReportPeriod.Week);
        var document = ReportText.Document(report, allRecords: true);
        var pdf = await app.Get<IReportPdfRenderer>().RenderAsync(document);

        var raw = Encoding.Latin1.GetString(pdf);
        Assert.Contains("/Type /Pages /Kids [", raw, StringComparison.Ordinal);
        Assert.Contains("/Count 1 >>", raw, StringComparison.Ordinal);
        Assert.Equal(document.Sections.Count, Regex.Matches(raw, "/S /H2 ").Count);
        Assert.DoesNotContain("/S /Figure", raw, StringComparison.Ordinal); // sem treinos, sem gráfico
    }

    [Fact]
    public void Wrap_keeps_every_line_within_the_width_and_cuts_long_words()
    {
        var document = new PdfDocument();
        var font = document.AddFont(LoadInter());
        const double size = 10, width = 120;
        var text = "Supino inclinado com halteres e pegada neutra " + new string('x', 80) + " fim";

        var lines = PdfTextLayout.Wrap(font, size, text, width);
        Assert.True(lines.Count >= 4);
        Assert.All(lines, l => Assert.True(font.Width(l, size) <= width, $"\"{l}\" passou da largura"));
        Assert.Equal(text.Replace(" ", "", StringComparison.Ordinal), string.Concat(lines).Replace(" ", "", StringComparison.Ordinal));
        Assert.Equal([""], PdfTextLayout.Wrap(font, size, "", width));

        var fitted = PdfTextLayout.Fit(font, size, text, width);
        Assert.EndsWith("…", fitted, StringComparison.Ordinal);
        Assert.True(font.Width(fitted, size) <= width);
    }

    private static TrueTypeFont LoadInter()
    {
        using var stream = typeof(ReportPdfRenderer).Assembly.GetManifestResourceStream("GymTrack.Infrastructure.Fonts.Inter-Regular.ttf")!;
        return TrueTypeFont.Load(stream);
    }

    /// <summary>Tamanho de cada glifo pelo "loca" (longo) do subconjunto.</summary>
    private static int[] GlyphLengths(byte[] font)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        int loca = 0, glyphs = 0;
        for (var i = 0; i < count; i++)
        {
            var record = 12 + i * 16;
            var tag = Encoding.ASCII.GetString(font, record, 4);
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
            if (tag == "loca") loca = offset;
            if (tag == "maxp") glyphs = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(offset + 4));
        }
        return Enumerable.Range(0, glyphs).Select(g =>
            (int)(BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(loca + (g + 1) * 4)) - BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(loca + g * 4))))
            .ToArray();
    }

    private static string Inflate(byte[] pdf, int start, int length)
    {
        using var input = new ZLibStream(new MemoryStream(pdf, start, length), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static string Hex(string text) => $"<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))}>";
}

/// <summary>Dados dos testes de relatório (perfil com treinos, atividade, alimentação, água, peso e medidas).</summary>
internal static class ReportSeed
{
    private static readonly DateTime Today = new(2026, 12, 5, 15, 0, 0, DateTimeKind.Utc);

    /// <summary>Treino às 09:00 do dia (horário local) com a carga informada em todas as séries.</summary>
    private static async Task TrainOnAsync(TestApp app, Guid template, DateOnly day, decimal weightKg)
    {
        app.Clock.UtcNow = new DateTime(day.Year, day.Month, day.Day, 12, 0, 0, DateTimeKind.Utc);
        await app.RunSessionAsync(template, weightKg);
    }

    /// <summary>
    /// Novembro: treinos em 02/11 (40 kg), 04/11 (42 kg) e 20/11 (45 kg); dezembro: 02/12 (47,5 kg). Atividade, alimentação,
    /// água, peso e cintura nos dois meses.
    /// </summary>
    public static async Task<TestApp> CreateAsync()
    {
        var app = await TestApp.CreateAsync();
        app.Clock.UtcNow = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        var (_, template) = await app.CreateProgramAsync("Programa", true, "A", "supino-reto-barra");
        await TrainOnAsync(app, template, new DateOnly(2026, 11, 2), 40);
        await TrainOnAsync(app, template, new DateOnly(2026, 11, 4), 42);
        await TrainOnAsync(app, template, new DateOnly(2026, 11, 20), 45);
        await TrainOnAsync(app, template, new DateOnly(2026, 12, 2), 47.5m);
        app.Clock.UtcNow = Today;

        await app.Get<SettingsService>().UpdateGoalsAsync(new DailyGoals(Steps: 7000, CaloriesKcal: 800, WaterMl: 2000));
        var activity = app.Get<ActivityService>();
        await activity.SaveDayAsync(new ActivityDayInput(new DateOnly(2026, 11, 2), 5000, null, null, null, null));
        await activity.SaveDayAsync(new ActivityDayInput(new DateOnly(2026, 12, 1), 8000, 6.2m, 420, null, null));
        await activity.SaveDayAsync(new ActivityDayInput(new DateOnly(2026, 12, 3), 6000, null, null, null, null));

        var rice = await app.Get<FoodService>().CreateAsync(new FoodInput("Arroz", FoodCategory.Cereals, null, FoodUnit.Gram, 100, 130, null, 28m, 0.2m, null));
        var nutrition = app.Get<NutritionService>();
        await nutrition.AddEntryAsync(new FoodEntryInput(new DateOnly(2026, 11, 3), MealType.Lunch, rice, 100));
        await nutrition.AddEntryAsync(new FoodEntryInput(new DateOnly(2026, 12, 2), MealType.Lunch, rice, 200));

        var water = app.Get<HydrationService>();
        await water.AddAsync(new DateOnly(2026, 12, 1), 500);
        await water.AddAsync(new DateOnly(2026, 12, 1), 1000);
        await water.AddAsync(new DateOnly(2026, 12, 2), 2000);

        var body = app.Get<BodyMeasurementService>();
        await body.SaveEntryAsync(null, new BodyEntryInput(new DateOnly(2026, 11, 28), new TimeOnly(7, 0), 81m, null));
        await body.SaveEntryAsync(null, new BodyEntryInput(new DateOnly(2026, 12, 1), new TimeOnly(7, 0), 80.5m, 20m));
        await body.SaveEntryAsync(null, new BodyEntryInput(new DateOnly(2026, 12, 4), new TimeOnly(7, 0), 80m, 19.5m));
        var sites = app.Get<BodyCircumferenceService>();
        await sites.SaveDayAsync(new DateOnly(2026, 11, 10), [new CircumferenceInput(CircumferenceSite.Waist, 85m)]);
        await sites.SaveDayAsync(new DateOnly(2026, 12, 3), [new CircumferenceInput(CircumferenceSite.Waist, 83.5m)]);
        return app;
    }
}
