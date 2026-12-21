using System.Globalization;
using System.Text;
using GymTrack.Domain.Entities;

namespace GymTrack.Mobile.Helpers;

/// <summary>
/// Geometria do mapa corporal da recuperação muscular: desenho próprio do GymTrack (formas simplificadas, sem arte de
/// terceiros), compartilhado pelo celular e pelo computador (arquivo ligado no csproj do Desktop, como Icons.cs).
/// Cada figura (frente e costas) ocupa uma caixa de 100 × 230; as regiões são caminhos SVG absolutos (M, L, C, Z)
/// desenhados para o lado esquerdo da imagem e espelhados para o direito.
/// </summary>
public static class BodyMapGeometry
{
    public const float FigureWidth = 100;
    public const float FigureHeight = 230;

    /// <summary>Região do desenho. <see cref="MuscleGroupId"/> 0 = parte neutra (cabeça, mãos, joelhos, pés…).</summary>
    public sealed record Region(int MuscleGroupId, bool IsBack, string Path);

    private const string Head = "M 41 15 C 41 7 45 3.5 50 3.5 C 55 3.5 59 7 59 15 C 59 23 55 27 50 27 C 45 27 41 23 41 15 Z";
    private const string Neck = "M 45.5 25 L 54.5 25 L 55.5 33 L 44.5 33 Z";
    private const string Deltoid = "M 32 37 C 25 37 20.5 41 20 48 C 19.8 52 20.5 56 21.5 59 C 24 55 27.5 50.5 31 47 C 32.2 43.5 32.6 40 32 37 Z";
    private const string UpperArm = "M 21.6 61.5 C 24.5 56.5 28 52 31.2 48.8 C 32 55.5 31.6 63 30 70 C 29 75 27.6 79 26.2 82 L 19.6 82 C 18.6 75 19 67.5 21.6 61.5 Z";
    private const string Forearm = "M 19.6 84.5 L 26.2 84.5 C 26.6 92.5 25 102.5 22.6 113 L 16.6 113 C 15.6 104 16.6 93 19.6 84.5 Z";
    private const string Hand = "M 16.2 115 L 22.8 115 C 23.2 120 22.2 125 19.8 128 C 17.4 127 15.6 122 16.2 115 Z";
    private const string Knee = "M 37.2 172 L 43.6 172 C 44.6 175 44.2 178 43.2 180 L 37.6 180 C 36.6 178 36.4 175 37.2 172 Z";
    private const string Foot = "M 38.2 216 L 44.2 216 C 45.6 220 46.2 224 45.2 227 L 36.6 227 C 36.6 223 37.1 219 38.2 216 Z";

    // Frente
    private const string TrapsFront = "M 44.5 30.5 C 41.5 33.2 37.5 35.2 33.6 36.4 L 44.3 37.4 Z";
    private const string Chest = "M 33.8 38.6 L 49 38.6 L 49 58 C 44 61.2 38.2 61.2 33.6 58.2 C 31.8 52 31.8 45 33.8 38.6 Z";
    private const string AbsCenter = "M 40 62.5 L 60 62.5 L 60.8 97.5 C 56.8 101.5 43.2 101.5 39.2 97.5 Z";
    private const string Oblique = "M 33.8 61.4 C 35.4 62.2 36.8 62.8 38.2 63.2 L 37.4 96.8 C 35.6 94 34.2 90 33.6 86 C 33 78 33.1 69.5 33.8 61.4 Z";
    private const string Pelvis = "M 37.4 100.8 C 42.5 104.6 57.5 104.6 62.6 100.8 L 66 110.8 C 60.5 112 55 113.4 50 117 C 45 113.4 39.5 112 34 110.8 Z";
    private const string Quadriceps = "M 33.6 112.6 C 39.2 113.8 44.6 115.4 48.8 118.6 L 48 160 C 47 165 45.6 168 43.2 170 L 37.2 170 C 34.2 165 32.2 155 31.6 145 C 31.1 133 31.8 121.5 33.6 112.6 Z";
    private const string Shin = "M 37.2 182 L 44 182 C 45.4 192 45 203 43.6 214 L 38.6 214 C 36.6 203 35.9 192 37.2 182 Z";

    // Costas
    private const string TrapsBack = "M 44.6 28.6 L 55.4 28.6 C 59.5 32 63.5 34.6 66.4 36.6 C 61.6 41.4 57.2 50 50 62.5 C 42.8 50 38.4 41.4 33.6 36.6 C 36.5 34.6 40.5 32 44.6 28.6 Z";
    private const string Lats = "M 32.6 39.2 C 37.6 43.6 43 53.5 48.8 64.6 L 48.8 98 C 45 99.2 41.2 99 38.2 97 C 36 88 34 75.5 31.6 62.5 C 31 54.5 31.3 46.5 32.6 39.2 Z";
    private const string Glute = "M 34.4 101 C 40 102 45 102 49 101 L 49 125.5 C 46.5 129.6 41.5 131.2 37.4 129.6 C 33.4 127.8 32.4 121 32.5 114 C 32.6 109.5 33.2 105 34.4 101 Z";
    private const string Hamstrings = "M 34.2 131.4 C 39.2 133.2 44 133.2 49 131.4 L 48 160 C 47 165 45.6 168 43.2 170 L 37.2 170 C 34.2 165 32.4 155 32.1 145 C 31.9 140 32.7 135.5 34.2 131.4 Z";
    private const string Calf = "M 37.2 182 L 44 182 C 46.6 188 47.1 196 45.6 203 C 44.6 208 43.6 211 43.2 214 L 38.6 214 C 37.6 210 36.1 206 35.6 201 C 34.6 194 35.1 187 37.2 182 Z";

    public static IReadOnlyList<Region> Regions { get; } = Build();

    private static List<Region> Build()
    {
        var regions = new List<Region>();
        void Center(int group, bool back, string path) => regions.Add(new Region(group, back, path));
        void Pair(int group, bool back, string path)
        {
            regions.Add(new Region(group, back, path));
            regions.Add(new Region(group, back, Mirror(path)));
        }

        foreach (var back in new[] { false, true })
        {
            Center(0, back, Head);
            Center(0, back, Neck);
            Pair(MuscleGroupIds.Shoulders, back, Deltoid);
            Pair(back ? MuscleGroupIds.Triceps : MuscleGroupIds.Biceps, back, UpperArm);
            Pair(MuscleGroupIds.Forearms, back, Forearm);
            Pair(0, back, Hand);
            Pair(0, back, Knee);
            Pair(0, back, Foot);
        }

        Pair(MuscleGroupIds.Traps, false, TrapsFront);
        Pair(MuscleGroupIds.Chest, false, Chest);
        Center(MuscleGroupIds.Abs, false, AbsCenter);
        Pair(MuscleGroupIds.Abs, false, Oblique);
        Center(0, false, Pelvis);
        Pair(MuscleGroupIds.Quadriceps, false, Quadriceps);
        Pair(0, false, Shin);

        Center(MuscleGroupIds.Traps, true, TrapsBack);
        Pair(MuscleGroupIds.Back, true, Lats);
        Pair(MuscleGroupIds.Glutes, true, Glute);
        Pair(MuscleGroupIds.Hamstrings, true, Hamstrings);
        Pair(MuscleGroupIds.Calves, true, Calf);
        return regions;
    }

    /// <summary>Linhas decorativas do abdômen (divisões), desenhadas com a cor do fundo sobre a região.</summary>
    public static IReadOnlyList<(float X1, float Y1, float X2, float Y2)> AbsLines { get; } =
    [
        (50f, 63f, 50f, 100f), (40.2f, 74f, 59.8f, 74f), (40.5f, 85f, 59.5f, 85f)
    ];

    /// <summary>Espelha um caminho (só comandos absolutos com pares de coordenadas): x → 100 − x.</summary>
    public static string Mirror(string path)
    {
        var tokens = path.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new StringBuilder();
        var isX = true;
        foreach (var token in tokens)
        {
            if (token.Length == 1 && char.IsLetter(token[0]))
            {
                result.Append(token).Append(' ');
                isX = true;
                continue;
            }
            var value = float.Parse(token, CultureInfo.InvariantCulture);
            if (isX) value = FigureWidth - value;
            result.Append(value.ToString("0.###", CultureInfo.InvariantCulture)).Append(' ');
            isX = !isX;
        }
        return result.ToString().TrimEnd();
    }
}
