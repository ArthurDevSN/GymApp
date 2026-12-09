using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace GymTrack.Desktop.Controls;

/// <summary>Comportamentos extras para caixas de texto (definidos por estilo, ex.: TextBox.number).</summary>
public static class TextBoxBehaviors
{
    /// <summary>Seleciona todo o texto ao receber o foco: digitar já substitui o valor (como nos campos numéricos do celular).</summary>
    public static readonly AttachedProperty<bool> SelectAllOnFocusProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("SelectAllOnFocus", typeof(TextBoxBehaviors));

    static TextBoxBehaviors()
    {
        SelectAllOnFocusProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            box.GotFocus -= OnGotFocus;
            if (e.NewValue is true) box.GotFocus += OnGotFocus;
        });
    }

    public static bool GetSelectAllOnFocus(TextBox box) => box.GetValue(SelectAllOnFocusProperty);

    public static void SetSelectAllOnFocus(TextBox box, bool value) => box.SetValue(SelectAllOnFocusProperty, value);

    private static void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        // Depois do clique que posiciona o cursor.
        if (sender is TextBox box) Dispatcher.UIThread.Post(box.SelectAll, DispatcherPriority.Input);
    }
}
