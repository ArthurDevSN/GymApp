using GymTrack.Mobile.Views;

namespace GymTrack.Mobile;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        foreach (var page in new[]
                 {
                     typeof(SettingsPage), typeof(ProgramDetailPage), typeof(ProgramEditPage), typeof(TemplateEditPage),
                     typeof(TemplateVersionsPage), typeof(ExerciseDetailPage), typeof(ExerciseEditPage), typeof(ExercisePickerPage),
                     typeof(SessionPage), typeof(SessionSummaryPage), typeof(SessionDetailPage), typeof(SessionComparePage),
                     typeof(ExerciseProgressPage), typeof(ImageViewerPage)
                 })
            Routing.RegisterRoute(page.Name, page);
    }
}
