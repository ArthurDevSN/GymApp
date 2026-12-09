using Android.Content.Res;
using GymTrack.Mobile.Helpers;
using Microsoft.Maui.Handlers;
using AColor = Android.Graphics.Color;
using AView = Android.Views.View;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>Ajustes visuais dos controles nativos do Android que não são expostos pelo XAML.</summary>
internal static class HandlerCustomizations
{
    public static void Apply()
    {
        // Campos de texto e seletores ficam dentro de "Field" (Border arredondado). Com fundo transparente,
        // o Android ainda desenha o sublinhado padrão do EditText; aqui ele é ocultado.
        EntryHandler.Mapper.AppendToMapping("Background", HideUnderlineWhenTransparent);
        EditorHandler.Mapper.AppendToMapping("Background", HideUnderlineWhenTransparent);
        PickerHandler.Mapper.AppendToMapping("Background", HideUnderlineWhenTransparent);
        DatePickerHandler.Mapper.AppendToMapping("Background", HideUnderlineWhenTransparent);

        // O SearchView do Android desenha um sublinhado próprio (search_plate) dentro do campo arredondado.
        SearchBarHandler.Mapper.AppendToMapping("GymTrackNoUnderline", (handler, _) =>
        {
            var searchView = handler.PlatformView;
            var context = searchView?.Context;
            if (searchView is null || context?.Resources is null)
                return;

            var plateId = context.Resources.GetIdentifier("search_plate", "id", context.PackageName);
            if (plateId != 0)
                searchView.FindViewById(plateId)?.SetBackgroundColor(AColor.Transparent);
        });
    }

    private static void HideUnderlineWhenTransparent(IViewHandler handler, IView view)
    {
        if (handler.PlatformView is not AView platformView)
            return;

        platformView.BackgroundTintList = ViewBackground.IsTransparent(view) ? ColorStateList.ValueOf(AColor.Transparent) : null;
    }
}
