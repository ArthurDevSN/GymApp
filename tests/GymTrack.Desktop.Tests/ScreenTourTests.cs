using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using GymTrack.Application.Abstractions;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Desktop.Helpers;
using GymTrack.Desktop.Services;
using GymTrack.Desktop.ViewModels;
using GymTrack.Domain.Enums;

namespace GymTrack.Desktop.Tests;

/// <summary>
/// Percorre todas as telas com dados de exemplo, nos temas escuro e claro, e falha se aparecer erro de binding,
/// exceção registrada ou alerta de erro. Com GYMTRACK_SCREENSHOTS definido, salva uma imagem de cada tela.
/// </summary>
public sealed class ScreenTourTests
{
    [AvaloniaFact]
    public async Task Every_screen_opens_without_errors_in_both_themes()
    {
        await Ui.OpenAsync();
        Ui.Capture("00-inicio-vazio");
        var pinProfile = await Ui.PinProfileAsync();

        await TourAsync(ThemePreference.Dark, "escuro", pinProfile);
        await TourAsync(ThemePreference.Light, "claro", pinProfile);
        ThemeHelper.Apply(ThemePreference.Dark);
        await Ui.OpenAsync();

        var failures = TestAppBuilder.Log.Failures.Distinct().ToList();
        Assert.True(failures.Count == 0, "Erros do Avalonia:\n" + string.Join("\n", failures));
        var errors = TestAppBuilder.Log.Errors.Distinct().ToList();
        Assert.True(errors.Count == 0, "Erros de binding:\n" + string.Join("\n", errors));
        Assert.False(File.Exists(Path.Combine(TestAppBuilder.DataDirectory, "logs", "erros.log")),
            "Exceções foram registradas no log de erros do app.");
    }

    private static async Task TourAsync(ThemePreference preference, string theme, ProfileSummary pinProfile)
    {
        // Ao entrar num perfil, o app aplica o tema dele: o tour reaplica o tema que está percorrendo.
        await Ui.EnterSampleProfileAsync();
        ThemeHelper.Apply(preference);
        await SampleScreensAsync(theme);
        await ProfileScreensAsync(preference, theme, pinProfile);
    }

    private static async Task SampleScreensAsync(string theme)
    {
        var nav = Ui.Navigation;
        await nav.ResetAsync();
        await Ui.SettleAsync();
        Ui.Capture($"01-inicio-{theme}");

        var program = (await Ui.Get<ProgramService>().ListAsync(null)).First(p => p.IsSample);
        var template = (await Ui.Get<ProgramService>().GetAsync(program.Id))!.Templates.First(t => !t.IsArchived);
        var sessions = await Ui.Get<HistoryService>().GetSessionsAsync(new SessionFilter());
        var lastSession = sessions.First();
        var session = (await Ui.Get<HistoryService>().GetSessionAsync(lastSession.Id))!;
        var exercise = session.OrderedExercises.First();

        await nav.SelectSectionAsync(AppSection.Programs);
        await Ui.SettleAsync();
        Ui.Capture($"02-treinos-{theme}");
        await Ui.GoAsync("ProgramDetailPage", ("id", program.Id));
        Ui.Capture($"03-programa-{theme}");
        var dialogs = Ui.Get<DialogService>();
        var detail = (ProgramDetailViewModel)nav.Current!.ViewModel;
        var menu = detail.MoreCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"03b-menu-{theme}");
        dialogs.Current!.CancelCommand.Execute(null);
        await menu;
        var prompt = detail.AddTemplateCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"03c-pergunta-{theme}");
        dialogs.Current!.CancelCommand.Execute(null);
        await prompt;
        await Ui.SettleAsync();
        await Ui.GoAsync("ProgramEditPage", ("id", program.Id));
        Ui.Capture($"04-programa-editar-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("TemplateEditPage", ("id", template.Id));
        Ui.Capture($"05-ficha-{theme}");
        await Ui.GoAsync("TemplateVersionsPage", ("id", template.Id));
        Ui.Capture($"06-ficha-versoes-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("ExercisePickerPage", ("title", "Adicionar à ficha"), ("onSelected", new Action<IReadOnlyList<Guid>>(_ => { })));
        Ui.Capture($"07-escolher-exercicios-{theme}");
        await nav.GoBackAsync();

        await nav.SelectSectionAsync(AppSection.Exercises);
        await Ui.SettleAsync();
        Ui.Capture($"08-exercicios-{theme}");
        await Ui.GoAsync("ExerciseDetailPage", ("id", exercise.ExerciseId));
        Ui.Capture($"09-exercicio-{theme}");
        await Ui.GoAsync("ExerciseEditPage", ("id", exercise.ExerciseId));
        Ui.Capture($"10-exercicio-editar-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("ImageViewerPage", ("path", exercise.ImagePath ?? ""), ("group", exercise.MuscleGroupId),
            ("title", exercise.ExerciseName), ("caption", "Legenda de exemplo (licença · autor)"));
        Ui.Capture($"11-imagem-{theme}");
        await nav.GoBackAsync();
        await Ui.GoAsync("ExerciseProgressPage", ("id", exercise.ExerciseId));
        Ui.Capture($"12-exercicio-evolucao-{theme}");

        await nav.SelectSectionAsync(AppSection.History);
        await Ui.SettleAsync();
        Ui.Capture($"13-historico-{theme}");
        var history = (HistoryViewModel)nav.Current!.ViewModel;
        history.ShowCalendarCommand.Execute(null);
        await Ui.SettleAsync();
        Ui.Capture($"14-historico-calendario-{theme}");
        history.ShowListCommand.Execute(null);
        await Ui.GoAsync("SessionDetailPage", ("id", lastSession.Id));
        Ui.Capture($"15-treino-detalhe-{theme}");
        await Ui.GoAsync("SessionComparePage", ("id", lastSession.Id));
        Ui.Capture($"16-comparar-escolha-{theme}");
        var compare = (SessionCompareViewModel)nav.Current!.ViewModel;
        if (compare.Candidates.Count > 0)
        {
            await compare.ChooseCommand.ExecuteAsync(compare.Candidates[0]);
            await Ui.SettleAsync();
            Ui.Capture($"17-comparar-{theme}");
        }

        await nav.SelectSectionAsync(AppSection.Progress);
        await Ui.SettleAsync(400);
        Ui.Capture($"18-evolucao-{theme}");

        // Recuperação muscular (Evolução › Treino): mapa corporal, fichas do programa, estímulo semanal, deload e tendência.
        await ((ProgressViewModel)nav.Current!.ViewModel).OpenRecoveryCommand.ExecuteAsync(null);
        await Ui.SettleAsync(300);
        var recovery = (RecoveryViewModel)nav.Current!.ViewModel;
        Assert.True(recovery.HasHistory);
        Assert.Equal(12, recovery.Muscles.Count);
        Assert.NotEmpty(recovery.Workouts);
        Assert.NotEmpty(recovery.Trends);
        Ui.Capture($"18a-recuperacao-{theme}");
        var recoveryScroll = nav.Current!.View.GetVisualDescendants().OfType<ScrollViewer>().First();
        recoveryScroll.Offset = new Avalonia.Vector(0, 900);
        await Ui.SettleAsync(300);
        Ui.Capture($"18a2-recuperacao-estimulo-{theme}");
        recovery.ToggleHowItWorksCommand.Execute(null);
        await Ui.SettleAsync();
        recoveryScroll.Offset = new Avalonia.Vector(0, recoveryScroll.Extent.Height);
        await Ui.SettleAsync(300);
        Ui.Capture($"18a3-recuperacao-calculo-{theme}");
        await recovery.OpenExerciseCommand.ExecuteAsync(recovery.Trends[0]);
        await Ui.SettleAsync(400);
        var trendView = (ExerciseProgressViewModel)nav.Current!.ViewModel;
        Assert.True(trendView.HasTrend);
        var trendScroll = nav.Current!.View.GetVisualDescendants().OfType<ScrollViewer>().First();
        trendScroll.Offset = new Avalonia.Vector(0, 520);
        await Ui.SettleAsync(300);
        Ui.Capture($"18a4-exercicio-tendencia-{theme}");
        await nav.GoBackAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Evolução › Corpo (pesagens do exemplo), histórico de peso, correção e novo registro.
        var progressView = (ProgressViewModel)nav.Current!.ViewModel;
        await progressView.SelectSegmentCommand.ExecuteAsync(progressView.Segments.First(c => c.Label == "Corpo"));
        await Ui.SettleAsync(1500); // os gráficos de linha terminam a animação de entrada
        Assert.True(progressView.HasBodyData);
        Assert.True(progressView.HasWeightChart);
        Assert.NotEmpty(progressView.RecentWeights);
        Ui.Capture($"18b-evolucao-corpo-{theme}");
        // Parte de baixo: tendência, evolução pela tendência, comparação com o período anterior e composição.
        Assert.NotEmpty(progressView.TrendLines);
        Assert.Equal(4, progressView.WindowLines.Count);
        Assert.True(progressView.HasComparison);
        var bodyScroll = nav.Current!.View.GetVisualDescendants().OfType<ScrollViewer>().First();
        bodyScroll.Offset = new Avalonia.Vector(0, 640);
        await Ui.SettleAsync(300);
        Ui.Capture($"18b2-evolucao-corpo-analise-{theme}");
        bodyScroll.Offset = default;
        await progressView.OpenWeightHistoryCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("WeightHistoryPage", nav.Current!.Route);
        var weights = (WeightHistoryViewModel)nav.Current.ViewModel;
        Assert.True(weights.HasEntries);
        Ui.Capture($"18c-peso-historico-{theme}");
        await weights.OpenCommand.ExecuteAsync(weights.Groups[0][0]);
        await Ui.SettleAsync();
        var weightEdit = (WeightEntryViewModel)nav.Current!.ViewModel;
        Assert.True(weightEdit.IsEditing);
        Assert.True(weightEdit.IsSample);
        Ui.Capture($"18d-peso-editar-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await weights.AddCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var weightNew = (WeightEntryViewModel)nav.Current!.ViewModel;
        Assert.False(weightNew.IsEditing);
        weightNew.ToggleCompositionCommand.Execute(null); // composição aberta para conferir o formulário completo
        await Ui.SettleAsync();
        Ui.Capture($"18e-peso-registrar-{theme}");
        await nav.GoBackAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Medidas do exemplo: locais, histórico, comparação e correção de um dia.
        await progressView.OpenMeasurementsCommand.ExecuteAsync(null);
        await Ui.SettleAsync(1500);
        var measurements = (MeasurementsViewModel)nav.Current!.ViewModel;
        Assert.True(measurements.HasData);
        Assert.True(measurements.CanCompare);
        Assert.NotEmpty(measurements.ComparisonLines);
        Ui.Capture($"18f-medidas-{theme}");
        await measurements.OpenDayCommand.ExecuteAsync(measurements.Days[0]);
        await Ui.SettleAsync();
        Assert.True(((MeasurementEntryViewModel)nav.Current!.ViewModel).IsSample);
        Ui.Capture($"18g-medidas-editar-{theme}");
        await nav.GoBackAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Fotos de evolução: não há fotos de exemplo; o tour adiciona três e as apaga no fim.
        var photoService = Ui.Get<ProgressPhotoService>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var (days, category, color) in new[] { (84, PhotoCategory.Front, SkiaSharp.SKColors.SteelBlue),
                     (0, PhotoCategory.Front, SkiaSharp.SKColors.IndianRed), (0, PhotoCategory.Side, SkiaSharp.SKColors.SeaGreen) })
            await using (var image = BodyEvolutionTests.Png(color))
                await photoService.AddAsync(image, ".png", new ProgressPhotoInput(today.AddDays(-days), category, null));
        await progressView.OpenPhotosCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var gallery = (ProgressPhotosViewModel)nav.Current!.ViewModel;
        Assert.True(gallery.HasPhotos);
        Ui.Capture($"18h-fotos-{theme}");
        await gallery.OpenCommand.ExecuteAsync(gallery.Groups[0][0]);
        await Ui.SettleAsync();
        Assert.True(((ProgressPhotoViewModel)nav.Current!.ViewModel).HasImage);
        Ui.Capture($"18i-foto-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await gallery.CompareCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.True(((PhotoCompareViewModel)nav.Current!.ViewModel).HasComparison);
        Ui.Capture($"18j-fotos-comparar-{theme}");
        await nav.GoBackAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        foreach (var photo in await photoService.ListAsync()) await photoService.DeleteAsync(photo.Id);

        // Evolução › Atividade (dias e atividades de exemplo), um dia, uma atividade física e as integrações.
        await progressView.SelectSegmentCommand.ExecuteAsync(progressView.Segments.First(c => c.Label == "Atividade"));
        await Ui.SettleAsync(1500); // gráficos de colunas
        Assert.True(progressView.HasActivity);
        Assert.False(progressView.ShowRanges);
        Assert.NotEmpty(progressView.RecentSessions);
        Assert.NotEmpty(progressView.RecentDays);
        Ui.Capture($"18k-evolucao-atividade-{theme}");
        var activityScroll = nav.Current!.View.GetVisualDescendants().OfType<ScrollViewer>().First();
        activityScroll.Offset = new Avalonia.Vector(0, 700);
        await Ui.SettleAsync(300);
        Ui.Capture($"18k2-evolucao-atividade-listas-{theme}");
        activityScroll.Offset = default;
        await progressView.OpenActivityDayCommand.ExecuteAsync(progressView.RecentDays[0]);
        await Ui.SettleAsync();
        Assert.Equal("ActivityDayPage", nav.Current!.Route);
        Assert.True(((ActivityDayViewModel)nav.Current.ViewModel).HasSampleValues);
        Ui.Capture($"18l-atividade-dia-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await progressView.OpenActivitySessionCommand.ExecuteAsync(progressView.RecentSessions[0]);
        await Ui.SettleAsync();
        Assert.Equal("ActivitySessionPage", nav.Current!.Route);
        Assert.True(((ActivitySessionViewModel)nav.Current.ViewModel).IsSample);
        Ui.Capture($"18m-atividade-fisica-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await progressView.OpenIntegrationsCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("HealthIntegrationPage", nav.Current!.Route);
        Ui.Capture($"18n-integracoes-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Evolução › Nutrição e as telas de alimentação. O exemplo não traz alimentos (o app não inventa valores nutricionais):
        // o tour cadastra um alimento de teste, registra no almoço, salva a refeição favorita e apaga tudo no fim.
        var foodService = Ui.Get<FoodService>();
        var nutritionService = Ui.Get<NutritionService>();
        var foodId = await foodService.CreateAsync(new FoodInput("Alimento de teste do tour", FoodCategory.Cereals, "Só para percorrer as telas",
            FoodUnit.Gram, 100m, 130m, 2.5m, 28m, 0.3m, null));
        var entryId = await nutritionService.AddEntryAsync(new FoodEntryInput(today, MealType.Lunch, foodId, 150m));
        var favoriteId = await nutritionService.SaveFavoriteMealAsync(today, MealType.Lunch, "Almoço de teste");
        await progressView.SelectSegmentCommand.ExecuteAsync(progressView.Segments.First(c => c.Label == "Nutrição"));
        await Ui.SettleAsync(1500); // gráfico de colunas
        Assert.True(progressView.IsNutrition);
        Assert.True(progressView.HasNutrition);
        Assert.False(progressView.ShowRanges);
        Ui.Capture($"18o-evolucao-nutricao-{theme}");

        // Diário de hoje: as oito refeições, o almoço com o registro de teste.
        await progressView.OpenFoodDiaryCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("FoodDiaryPage", nav.Current!.Route);
        var diary = (FoodDiaryViewModel)nav.Current.ViewModel;
        Assert.Equal(8, diary.Meals.Count);
        var lunch = diary.Meals.First(m => m.Meal == MealType.Lunch);
        Assert.True(lunch.HasEntries);
        Assert.False(diary.ShowLibraryNote);
        Ui.Capture($"18p-diario-{theme}");

        // Adicionar no almoço: alimentos em modo de escolha e o registro da quantidade.
        await diary.AddFoodCommand.ExecuteAsync(lunch);
        await Ui.SettleAsync();
        Assert.Equal("FoodsPage", nav.Current!.Route);
        var picking = (FoodsViewModel)nav.Current.ViewModel;
        Assert.True(picking.IsPicking);
        Assert.DoesNotContain(picking.Filters, f => f.Label == "Arquivados");
        Ui.Capture($"18q-alimentos-escolher-{theme}");
        await picking.OpenCommand.ExecuteAsync(picking.Items.First(i => i.Id == foodId));
        await Ui.SettleAsync();
        Assert.Equal("FoodEntryPage", nav.Current!.Route);
        var newEntry = (FoodEntryViewModel)nav.Current.ViewModel;
        Assert.False(newEntry.IsEditing);
        Assert.True(newEntry.HasPreview);
        Ui.Capture($"18q2-registrar-alimento-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Corrigir o registro do almoço.
        await diary.OpenEntryCommand.ExecuteAsync(diary.Meals.First(m => m.Meal == MealType.Lunch).Entries[0]);
        await Ui.SettleAsync();
        Assert.Equal("FoodEntryPage", nav.Current!.Route);
        Assert.True(((FoodEntryViewModel)nav.Current.ViewModel).IsEditing);
        Ui.Capture($"18q3-corrigir-registro-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Alimentos (cuidar da lista), edição do alimento usado e cadastro novo.
        await diary.OpenFoodsCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("FoodsPage", nav.Current!.Route);
        var foodList = (FoodsViewModel)nav.Current.ViewModel;
        Assert.False(foodList.IsPicking);
        Assert.Contains(foodList.Items, i => i.Id == foodId);
        Ui.Capture($"18r-alimentos-{theme}");
        await foodList.OpenCommand.ExecuteAsync(foodList.Items.First(i => i.Id == foodId));
        await Ui.SettleAsync();
        Assert.Equal("FoodEditPage", nav.Current!.Route);
        var foodEdit = (FoodEditViewModel)nav.Current.ViewModel;
        Assert.True(foodEdit.IsEditing);
        Assert.True(foodEdit.HasEntries);
        Ui.Capture($"18r2-alimento-editar-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await foodList.CreateCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("FoodEditPage", nav.Current!.Route);
        Assert.False(((FoodEditViewModel)nav.Current.ViewModel).IsEditing);
        Ui.Capture($"18r3-alimento-novo-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Refeições favoritas e, pelas opções do jantar, as refeições anteriores para reutilizar.
        await diary.OpenFavoriteMealsCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("MealsPage", nav.Current!.Route);
        Assert.True(((MealsViewModel)nav.Current.ViewModel).HasFavorites);
        Ui.Capture($"18s-refeicoes-favoritas-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        var mealOptions = diary.MealOptionsCommand.ExecuteAsync(diary.Meals.First(m => m.Meal == MealType.Dinner));
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Assert.Equal("Jantar", dialogs.Current!.Title);
        Ui.Capture($"18s2-opcoes-refeicao-{theme}");
        dialogs.Current.Choose(dialogs.Current.Options.First(o => o.Text == "Reutilizar refeição anterior"));
        await mealOptions;
        await Ui.SettleAsync();
        Assert.Equal("MealsPage", nav.Current!.Route);
        var reuse = (MealsViewModel)nav.Current.ViewModel;
        Assert.True(reuse.IsPast);
        Assert.Contains(reuse.PastMeals, m => m.Meal == MealType.Lunch && m.Date == today);
        Ui.Capture($"18s3-reutilizar-refeicao-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Detalhes nutricionais do dia e dos últimos 30 dias.
        await diary.OpenDetailsCommand.ExecuteAsync(null);
        await Ui.SettleAsync(1500); // gráfico de colunas
        Assert.Equal("NutritionDetailsPage", nav.Current!.Route);
        Assert.True(((NutritionDetailsViewModel)nav.Current.ViewModel).HasEntries);
        Ui.Capture($"18t-nutricao-detalhes-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Água: ontem sempre tem registros de exemplo (hoje, só depois das 8h); o editor de um registro.
        await diary.OpenWaterCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("HydrationPage", nav.Current!.Route);
        var water = (HydrationViewModel)nav.Current.ViewModel;
        Assert.True(water.HasHistory);
        water.PreviousDayCommand.Execute(null);
        // O período termina no dia escolhido: quando mostra ontem, a carga de ontem terminou.
        var yesterday = Labels.DateShort(today.AddDays(-1));
        await Ui.WaitAsync(() => water.HistoryTitle.EndsWith(yesterday, StringComparison.Ordinal));
        await Ui.SettleAsync();
        Assert.True(water.HasEntries);
        Assert.True(water.HasSamples);
        Ui.Capture($"18u-agua-{theme}");
        water.EditEntryCommand.Execute(water.Entries[0]);
        await Ui.SettleAsync();
        Assert.True(water.IsEditingEntry);
        Ui.Capture($"18u2-agua-corrigir-{theme}");
        water.CancelEditCommand.Execute(null);
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Balanço energético do dia, com a explicação do cálculo aberta.
        await diary.OpenEnergyCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("EnergyBalancePage", nav.Current!.Route);
        var energyView = (EnergyBalanceViewModel)nav.Current.ViewModel;
        Assert.True(energyView.HasConsumed);
        Ui.Capture($"18v-balanco-{theme}");
        energyView.ToggleHowItWorksCommand.Execute(null);
        await Ui.SettleAsync();
        // A explicação do cálculo fica no fim da página: rola até ela para a captura.
        var energyScroll = nav.Current!.View.GetVisualDescendants().OfType<ScrollViewer>().First();
        energyScroll.Offset = new Avalonia.Vector(0, energyScroll.Extent.Height);
        await Ui.SettleAsync(300);
        Ui.Capture($"18v2-balanco-calculo-{theme}");
        energyScroll.Offset = default;
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Limpeza para o outro tema: sem registro nem favorita, o alimento nunca usado é apagado (não arquivado).
        await nutritionService.DeleteFavoriteMealAsync(favoriteId);
        await nutritionService.DeleteEntryAsync(entryId);
        Assert.Equal(FoodRemoval.Deleted, await foodService.DeleteOrArchiveAsync(foodId));

        // A Evolução volta ao segmento Treino para o tour do outro tema.
        await progressView.SelectSegmentCommand.ExecuteAsync(progressView.Segments.First(c => c.Label == "Treino"));
        await Ui.SettleAsync();

        await nav.SelectSectionAsync(AppSection.Settings);
        await Ui.SettleAsync();
        Ui.Capture($"19-configuracoes-{theme}");

        // Treino completo: iniciar, concluir uma série (cronômetro de descanso), finalizar e ver o resumo.
        await nav.SelectSectionAsync(AppSection.Home);
        await Ui.Get<WorkoutLauncher>().StartTemplateAsync(template.Id);
        await Ui.SettleAsync();
        Assert.Equal("SessionPage", nav.Current!.Route);
        var workout = (SessionViewModel)nav.Current.ViewModel;
        Ui.Capture($"20-treino-{theme}");
        await workout.Exercises[0].Sets[0].ToggleCompleteCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Ui.Capture($"21-treino-descanso-{theme}");

        var finishing = workout.FinishCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"22-dialogo-{theme}");
        dialogs.Current!.AcceptCommand.Execute(null);
        await finishing;
        await Ui.SettleAsync();
        Assert.Equal("SessionSummaryPage", nav.Current!.Route);
        Ui.Capture($"23-resumo-{theme}");
        Ui.Get<RestTimerService>().Cancel();
    }

    /// <summary>
    /// Perfis: menu do perfil no menu lateral, troca, aviso de perfis no Início, lista, edição (PIN e exclusão),
    /// desbloqueio ao trocar e as telas de abertura (escolher, criar e digitar o PIN).
    /// </summary>
    private static async Task ProfileScreensAsync(ThemePreference preference, string theme, ProfileSummary pinProfile)
    {
        var nav = Ui.Navigation;
        var dialogs = Ui.Get<DialogService>();
        var main = Ui.Get<MainWindowViewModel>();
        var mainProfile = (await Ui.Get<ProfileService>().ListAsync()).First(p => p.Name == Ui.MainProfileName);
        await nav.ResetAsync();
        await Ui.SettleAsync();

        // Menu do perfil (perfil de exemplo em uso): os outros perfis, editar e gerenciar.
        var button = Ui.Window.FindControl<Button>("ProfileButton")!;
        Assert.True(button.IsVisible);
        button.Flyout!.ShowAt(button);
        await Ui.WaitAsync(() => main.OtherProfiles.Any(p => p.Id == mainProfile.Id) && main.OtherProfiles.Any(p => p.Id == pinProfile.Id));
        await Ui.SettleAsync();
        Ui.Capture($"24-menu-perfil-{theme}");
        button.Flyout.Hide();

        // Troca pelo menu para o perfil principal (sem PIN), com o aviso de perfis de quem atualizou o app.
        await Ui.Get<SettingsService>().UpdateDeviceAsync(d => d.ShowProfilesIntro = true);
        await main.SwitchProfileCommand.ExecuteAsync(main.OtherProfiles.First(p => p.Id == mainProfile.Id));
        ThemeHelper.Apply(preference);
        await Ui.SettleAsync();
        Assert.Equal(mainProfile.Id, Ui.Session.ProfileId);
        Assert.Equal(Ui.MainProfileName, main.Profile?.Name);
        var home = (DashboardViewModel)nav.Current!.ViewModel;
        Assert.True(home.ShowProfilesIntro);
        Ui.Capture($"25-inicio-perfil-{theme}");
        await home.DismissProfilesIntroCommand.ExecuteAsync(null);
        Assert.False((await Ui.Get<SettingsService>().GetDeviceAsync()).ShowProfilesIntro);

        await Ui.GoAsync("//settings/ProfilesPage");
        Ui.Capture($"26-perfis-{theme}");
        await Ui.GoAsync("ProfileEditPage", ("id", mainProfile.Id));
        Ui.Capture($"27-perfil-editar-{theme}");
        var edit = (ProfileEditViewModel)nav.Current!.ViewModel;
        await edit.OpenSummaryCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var summary = (ProfileSummaryViewModel)nav.Current!.ViewModel;
        Assert.Equal(Ui.MainProfileName, summary.Name);
        Assert.NotEmpty(summary.Personal);
        Ui.Capture($"27b-perfil-resumo-{theme}");
        await nav.GoBackAsync();
        await edit.OpenGoalsCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.IsType<DailyGoalsViewModel>(nav.Current!.ViewModel);
        Ui.Capture($"27c-metas-{theme}");
        await nav.GoBackAsync();
        await Ui.SettleAsync();
        Assert.Same(edit, nav.Current!.ViewModel);
        edit.StartSetPinCommand.Execute(null);
        await Ui.SettleAsync();
        Ui.Capture($"28-perfil-pin-{theme}");
        edit.CancelPinCommand.Execute(null);
        var deleting = edit.StartDeleteCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        var skipBackup = dialogs.Current!.Options.First(o => o.Text == "Continuar sem backup");
        skipBackup.Command.Execute(skipBackup);
        await deleting;
        await Ui.SettleAsync();
        Assert.True(edit.IsDeleteFormVisible);
        Ui.Capture($"29-perfil-excluir-{theme}");
        edit.CancelDeleteCommand.Execute(null);
        await nav.GoBackAsync();
        await Ui.SettleAsync();

        // Troca para um perfil com PIN: o desbloqueio abre por cima da tela atual (Cancelar volta).
        await Ui.Flow.SwitchToAsync(pinProfile.Id);
        await Ui.SettleAsync();
        Assert.Equal("ProfileUnlockPage", nav.Current!.Route);
        var unlock = (ProfileUnlockViewModel)nav.Current.ViewModel;
        Ui.Capture($"30-desbloquear-{theme}");
        unlock.Pin = "1357";
        await unlock.SubmitCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.True(unlock.IsError);
        Assert.Equal(mainProfile.Id, Ui.Session.ProfileId);
        Ui.Capture($"31-desbloquear-erro-{theme}");
        var forgot = unlock.ForgotPinCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => dialogs.Current is not null);
        Ui.Capture($"31b-codigo-recuperacao-{theme}");
        dialogs.Current!.CancelCommand.Execute(null);
        await forgot;
        await unlock.ChooseOtherCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        Assert.Equal("ProfilesPage", nav.Current!.Route);

        // Abertura do app: escolher o perfil, criar um novo a partir da lista e digitar o PIN.
        await Ui.Session.SignOutAsync();
        await Ui.Flow.ShowChooserAsync();
        await Ui.SettleAsync();
        Assert.Null(main.Profile);
        var chooser = (ProfilesViewModel)Ui.Flow.Gate!.ViewModel;
        Assert.True(chooser.IsChooser);
        Ui.Capture($"32-abertura-escolher-{theme}");
        await chooser.AddCommand.ExecuteAsync(null);
        await Ui.SettleAsync();
        var create = (ProfileEditViewModel)Ui.Flow.Gate!.ViewModel;
        Assert.True(create.CanGoBackToChooser);
        Ui.Capture($"33-abertura-novo-perfil-{theme}");
        await create.RequestBackAsync(); // Esc ou "Voltar à lista de perfis"
        await Ui.SettleAsync();
        chooser = (ProfilesViewModel)Ui.Flow.Gate!.ViewModel;
        await chooser.OpenCommand.ExecuteAsync(chooser.Profiles.First(p => p.Id == pinProfile.Id));
        await Ui.SettleAsync();
        var startUnlock = (ProfileUnlockViewModel)Ui.Flow.Gate!.ViewModel;
        Assert.False(startUnlock.IsSwitching);
        Ui.Capture($"34-abertura-pin-{theme}");
        startUnlock.Pin = Ui.PinProfilePin;
        await startUnlock.SubmitCommand.ExecuteAsync(null);
        await Ui.WaitAsync(() => Ui.Flow.Gate is null);
        ThemeHelper.Apply(preference);
        await Ui.SettleAsync();
        Assert.Equal(pinProfile.Id, Ui.Session.ProfileId);
        Assert.Equal(Ui.PinProfileName, main.Profile?.Name);
        Assert.Equal("DashboardPage", nav.Current!.Route);
        Ui.Capture($"35-inicio-outro-perfil-{theme}");

        await Ui.EnterAsync(mainProfile.Id);
    }
}
