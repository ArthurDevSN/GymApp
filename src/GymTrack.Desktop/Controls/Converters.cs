using Avalonia.Data.Converters;

namespace GymTrack.Desktop.Controls;

/// <summary>Conversores simples usados nas telas.</summary>
public static class Converters
{
    /// <summary>Itens arquivados aparecem esmaecidos.</summary>
    public static readonly IValueConverter ArchivedOpacity =
        new FuncValueConverter<bool, double>(archived => archived ? 0.55 : 1.0);
}
