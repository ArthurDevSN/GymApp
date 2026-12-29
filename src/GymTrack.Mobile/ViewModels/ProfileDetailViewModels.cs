using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Application.Text;
using GymTrack.Mobile.Helpers;
using GymTrack.Mobile.Services;
using GymTrack.Mobile.Views;

namespace GymTrack.Mobile.ViewModels;

/// <summary>Metas diárias do perfil em uso. Cada meta é opcional; o app não sugere nem calcula metas.</summary>
public sealed partial class DailyGoalsViewModel(AppServices services) : BaseViewModel(services)
{
    private bool _loaded;

    [ObservableProperty] public partial string StepsText { get; set; } = "";
    [ObservableProperty] public partial string CaloriesText { get; set; } = "";
    [ObservableProperty] public partial string ProteinText { get; set; } = "";
    [ObservableProperty] public partial string CarbsText { get; set; } = "";
    [ObservableProperty] public partial string FatText { get; set; } = "";
    [ObservableProperty] public partial string FiberText { get; set; } = "";
    [ObservableProperty] public partial string WaterText { get; set; } = "";

    protected override async Task LoadAsync()
    {
        if (_loaded) return; // o que foi digitado não se perde quando a tela reaparece
        _loaded = true;
        var goals = await Services.Settings.GetGoalsAsync();
        StepsText = Text(goals.Steps);
        CaloriesText = Text(goals.CaloriesKcal);
        ProteinText = Text(goals.ProteinG);
        CarbsText = Text(goals.CarbsG);
        FatText = Text(goals.FatG);
        FiberText = Text(goals.FiberG);
        WaterText = Text(goals.WaterMl);
    }

    [RelayCommand]
    private Task Save() => RunAsync(async () =>
    {
        var goals = DailyGoals.Parse(StepsText, CaloriesText, ProteinText, CarbsText, FatText, FiberText, WaterText);
        await Services.Settings.UpdateGoalsAsync(goals);
        Services.Haptics.Success();
        await Dialogs.ToastAsync("Metas salvas");
        await Navigation.GoBackAsync();
    });

    private static string Text(int? value) => value?.ToString(Labels.Culture) ?? "";
}

/// <summary>Resumo individual do perfil em uso: dados pessoais, metas, corpo e treinos.</summary>
public sealed partial class ProfileSummaryViewModel(AppServices services, ProfileService profiles) : BaseViewModel(services)
{
    // Dados recebidos pela sincronização com a tela aberta: recarrega.
    protected override bool ReloadsAfterSync => true;

    private Guid _profileId;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Initials { get; set; } = "";
    [ObservableProperty] public partial ImageSource? Photo { get; set; }
    [ObservableProperty] public partial bool HasPhoto { get; set; }
    [ObservableProperty] public partial string Since { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<SummaryLine> Personal { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<SummaryLine> Goals { get; set; } = [];
    [ObservableProperty] public partial bool HasGoals { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SummaryLine> Body { get; set; } = [];
    [ObservableProperty] public partial bool HasBody { get; set; }
    [ObservableProperty] public partial IReadOnlyList<SummaryLine> Training { get; set; } = [];

    protected override async Task LoadAsync()
    {
        var o = await profiles.GetOverviewAsync();
        _profileId = o.Profile.Id;
        Name = o.Profile.Name;
        Initials = o.Profile.Initials;
        Photo = MediaImage.Optional(o.Profile.PhotoPath);
        HasPhoto = Photo is not null;
        Since = o.Profile.HasPin ? "Perfil em uso · protegido por PIN" : "Perfil em uso";
        Personal = OverviewText.Personal(o);
        Goals = OverviewText.Goals(o.Goals);
        HasGoals = Goals.Count > 0;
        Body = OverviewText.Body(o);
        HasBody = Body.Count > 0;
        Training = OverviewText.Training(o);
    }

    [RelayCommand]
    private Task EditProfile() => Navigation.GoToAsync(nameof(ProfileEditPage), Params(("id", _profileId)));

    [RelayCommand]
    private Task EditGoals() => Navigation.GoToAsync(nameof(DailyGoalsPage));

    [RelayCommand]
    private Task RegisterWeight() => Navigation.GoToAsync(nameof(WeightEntryPage));
}
