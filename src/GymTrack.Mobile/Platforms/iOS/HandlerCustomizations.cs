using CoreGraphics;
using GymTrack.Mobile.Helpers;
using Microsoft.Maui.Handlers;
using UIKit;

namespace GymTrack.Mobile.Platforms.iOS;

/// <summary>Ajustes visuais dos controles nativos do iOS que não são expostos pelo XAML.</summary>
internal static class HandlerCustomizations
{
    // Dourado do tema; no tema claro, o tom escuro usado para texto (o iOS escolhe pelo modo claro/escuro em uso).
    private static readonly UIColor AccentTint = UIColor.FromDynamicProvider(traits =>
        traits.UserInterfaceStyle == UIUserInterfaceStyle.Dark
            ? UIColor.FromRGB(0xE0, 0xB2, 0x3E)
            : UIColor.FromRGB(0x83, 0x65, 0x0F));

    public static void Apply()
    {
        // Cor de destaque do sistema (cursor, botões dos alertas e da barra "OK", seletores): dourado em vez do azul padrão.
        WindowHandler.Mapper.AppendToMapping("GymTrackTint", (handler, _) => handler.PlatformView.TintColor = AccentTint);

        // Campos e seletores ficam dentro de "Field" (Border arredondado): sem a borda própria do UITextField.
        EntryHandler.Mapper.AppendToMapping("Background", (handler, view) => UpdateBorder(handler.PlatformView, view));
        PickerHandler.Mapper.AppendToMapping("Background", (handler, view) => UpdateBorder(handler.PlatformView, view));
        DatePickerHandler.Mapper.AppendToMapping("Background", (handler, view) => UpdateBorder(handler.PlatformView, view));

        // O teclado numérico do iPhone não tem tecla de confirmação: acrescenta uma barra com "OK".
        EntryHandler.Mapper.AppendToMapping("Keyboard", (handler, _) => UpdateDoneButton(handler.PlatformView));

        // Barra de busca sem o fundo cinza do UISearchBar.
        SearchBarHandler.Mapper.AppendToMapping("GymTrackMinimal", (handler, _) =>
        {
            if (handler.PlatformView is not { } searchBar) return;
            searchBar.SearchBarStyle = UISearchBarStyle.Minimal;
            searchBar.BackgroundImage = new UIImage();
        });
    }

    private static void UpdateBorder(UITextField? field, IView view)
    {
        if (field is null) return;
        field.BorderStyle = ViewBackground.IsTransparent(view) ? UITextBorderStyle.None : UITextBorderStyle.RoundedRect;
    }

    private static void UpdateDoneButton(UITextField? field)
    {
        if (field is null) return;
        var hasReturnKey = field.KeyboardType is not (UIKeyboardType.NumberPad or UIKeyboardType.DecimalPad
            or UIKeyboardType.PhonePad or UIKeyboardType.AsciiCapableNumberPad);
        if (hasReturnKey)
        {
            field.InputAccessoryView = null;
            return;
        }

        var weakField = new WeakReference<UITextField>(field);
        var toolbar = new UIToolbar(new CGRect(0, 0, 320, 44)) { AutoresizingMask = UIViewAutoresizing.FlexibleWidth };
        toolbar.Items =
        [
            new UIBarButtonItem(UIBarButtonSystemItem.FlexibleSpace),
            new UIBarButtonItem("OK", UIBarButtonItemStyle.Done, (_, _) =>
            {
                if (weakField.TryGetTarget(out var target)) target.ResignFirstResponder();
            })
        ];
        toolbar.SizeToFit();
        field.InputAccessoryView = toolbar;
    }
}
