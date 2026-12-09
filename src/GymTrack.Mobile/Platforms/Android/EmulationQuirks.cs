using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Primitives;
using AView = Android.Views.View;

namespace GymTrack.Mobile.Platforms.Android;

/// <summary>
/// Proteção para ambientes x86_64 com CPU emulada por software (ex.: emulador Android sem aceleração
/// de hardware, que usa o modo QEMU TCG).
/// <para>
/// Nesses ambientes, a instrução de conversão de ponto flutuante para inteiro devolve o maior inteiro
/// positivo para NaN (em vez do valor "indefinido" do x86 real), e o .NET acaba convertendo
/// <c>(int)float.NaN</c> em <c>int.MaxValue</c>. Ao criar cada view nativa, o MAUI converte o
/// MinimumWidth/MinimumHeight não definido (NaN) em pixels; com a conversão incorreta, todas as views
/// ficam com tamanho mínimo "infinito" e o layout quebra (apenas o primeiro elemento de cada tela aparece).
/// </para>
/// <para>
/// A detecção é feita uma única vez na inicialização. Em celulares reais (ARM64) e em emuladores com
/// aceleração de hardware a conversão é correta e nada é registrado — custo zero.
/// </para>
/// </summary>
internal static class EmulationQuirks
{
    public static void Apply()
    {
        if (!IsNaNToIntConversionBroken())
            return;

        // Executa depois da inicialização em lote do MAUI e restaura os mínimos corretos (0 quando não definidos).
        ViewHandler.ViewMapper.AppendToMapping("_InitializeBatchedProperties", (handler, view) =>
        {
            if (handler.PlatformView is not AView platformView || platformView.Context is not { } context)
                return;

            platformView.SetMinimumWidth((int)context.ToPixels(Dimension.ResolveMinimum(view.MinimumWidth)));
            platformView.SetMinimumHeight((int)context.ToPixels(Dimension.ResolveMinimum(view.MinimumHeight)));
        });
    }

    private static bool IsNaNToIntConversionBroken() =>
        Truncate(float.Parse("NaN", CultureInfo.InvariantCulture)) != 0;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Truncate(float value) => (int)value;
}
