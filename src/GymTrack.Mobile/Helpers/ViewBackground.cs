namespace GymTrack.Mobile.Helpers;

internal static class ViewBackground
{
    /// <summary>Verdadeiro quando o controle não tem fundo visível (nenhum ou totalmente transparente).</summary>
    public static bool IsTransparent(IView view) => view.Background switch
    {
        null => true,
        SolidPaint solid => solid.Color is null || solid.Color.Alpha <= 0,
        _ => false
    };
}
