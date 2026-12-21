using Android.App;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Util;
using AndroidX.Core.View;
using GymTrack.Application.Text;
using AScrollView = Android.Widget.ScrollView;
using ALinearLayout = Android.Widget.LinearLayout;
using ATextView = Android.Widget.TextView;
using AOrientation = Android.Widget.Orientation;
using AView = Android.Views.View;
using AMenuItem = Android.Views.IMenuItem;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>
/// Política de privacidade dos dados de saúde, aberta pelo próprio Health Connect (link na tela de permissões e nas
/// configurações do sistema). O Android 14 ou mais novo só mostra o pedido de permissões se o app tiver esta tela.
/// Declarada à mão no AndroidManifest.xml, antes do activity-alias ViewPermissionUsageActivity, que a liga à ação
/// VIEW_PERMISSION_USAGE; só o sistema pode abri-la (permissão START_VIEW_PERMISSION_USAGE no alias).
/// O texto é o mesmo da tela de integrações do app (<see cref="HealthPrivacyText"/>).
/// </summary>
[Register("com.gymtrack.app.HealthPrivacyActivity")]
public sealed class HealthPrivacyActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Title = HealthPrivacyText.Title;
        ActionBar?.SetDisplayHomeAsUpEnabled(true);

        var padding = Dp(20);
        var content = new ALinearLayout(this) { Orientation = AOrientation.Vertical };
        content.SetPadding(padding, Dp(8), padding, padding);
        foreach (var (heading, body) in HealthPrivacyText.Sections(HealthConnect.Name))
        {
            var title = new ATextView(this) { Text = heading };
            title.SetTextSize(ComplexUnitType.Sp, 18);
            title.SetTypeface(null, TypefaceStyle.Bold);
            title.SetPadding(0, Dp(16), 0, Dp(4));
            content.AddView(title);

            var text = new ATextView(this) { Text = body };
            text.SetTextSize(ComplexUnitType.Sp, 15);
            text.SetLineSpacing(0, 1.2f);
            content.AddView(text);
        }

        var scroll = new AScrollView(this) { FillViewport = true };
        scroll.AddView(content);
        // Tela inteira (edge-to-edge): o texto não fica sob a barra de navegação.
        ViewCompat.SetOnApplyWindowInsetsListener(scroll, new SystemBarsPadding());
        SetContentView(scroll);
    }

    public override bool OnOptionsItemSelected(AMenuItem item)
    {
        if (item.ItemId == global::Android.Resource.Id.Home)
        {
            Finish();
            return true;
        }
        return base.OnOptionsItemSelected(item);
    }

    private int Dp(int value) => (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, value, Resources!.DisplayMetrics);

    private sealed class SystemBarsPadding : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(AView? view, WindowInsetsCompat? insets)
        {
            if (view is null || insets is null) return insets;
            var bars = insets.GetInsets(WindowInsetsCompat.Type.SystemBars());
            if (bars is not null) view.SetPadding(bars.Left, 0, bars.Right, bars.Bottom);
            return insets;
        }
    }
}
