using System.Globalization;
using GymTrack.Domain.Enums;
using GymTrack.Domain.Services;

namespace GymTrack.Application.Text;

/// <summary>Textos em português brasileiro para enums e formatações.</summary>
public static class Labels
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("pt-BR");

    public static string Goal(TrainingGoal goal) => goal switch
    {
        TrainingGoal.Hypertrophy => "Hipertrofia",
        TrainingGoal.Strength => "Força",
        TrainingGoal.Cutting => "Cutting (definição)",
        TrainingGoal.Bulking => "Bulking (ganho de massa)",
        TrainingGoal.Endurance => "Resistência muscular",
        TrainingGoal.Maintenance => "Manutenção",
        TrainingGoal.Conditioning => "Condicionamento",
        _ => "Outro"
    };

    public static string Sex(BiologicalSex sex) => sex switch
    {
        BiologicalSex.Female => "Feminino",
        BiologicalSex.Male => "Masculino",
        _ => "Não informado"
    };

    public static string BodyGoalName(BodyGoal goal) => goal switch
    {
        BodyGoal.LoseFat => "Emagrecimento",
        BodyGoal.GainMuscle => "Hipertrofia",
        BodyGoal.GainWeight => "Ganho de peso",
        BodyGoal.Maintain => "Manutenção",
        BodyGoal.Performance => "Condicionamento físico",
        BodyGoal.Health => "Saúde e bem-estar",
        _ => "Não informado"
    };

    /// <summary>Ordem dos objetivos nas telas de perfil.</summary>
    public static IReadOnlyList<BodyGoal> BodyGoalChoices { get; } =
    [
        BodyGoal.NotInformed, BodyGoal.LoseFat, BodyGoal.GainMuscle, BodyGoal.GainWeight,
        BodyGoal.Maintain, BodyGoal.Performance, BodyGoal.Health
    ];

    public static string Experience(ExperienceLevel level) => level switch
    {
        ExperienceLevel.Beginner => "Iniciante",
        ExperienceLevel.Intermediate => "Intermediário",
        ExperienceLevel.Advanced => "Avançado",
        _ => "Não informado"
    };

    public static IReadOnlyList<ExperienceLevel> ExperienceChoices { get; } =
        [ExperienceLevel.NotInformed, ExperienceLevel.Beginner, ExperienceLevel.Intermediate, ExperienceLevel.Advanced];

    public static string UnitName(WeightUnit unit) => unit == WeightUnit.Lb ? "Libras (lb)" : "Quilogramas (kg)";

    public static IReadOnlyList<WeightUnit> UnitChoices { get; } = [WeightUnit.Kg, WeightUnit.Lb];

    /// <summary>Número inteiro com separador de milhar: "8.000".</summary>
    public static string Integer(int value) => value.ToString("N0", Culture);

    public static string Equipment(EquipmentType equipment) => equipment switch
    {
        EquipmentType.Barbell => "Barra",
        EquipmentType.Dumbbell => "Halteres",
        EquipmentType.Machine => "Máquina",
        EquipmentType.Cable => "Polia",
        EquipmentType.Bodyweight => "Peso corporal",
        EquipmentType.SmithMachine => "Smith Machine",
        EquipmentType.Kettlebell => "Kettlebell",
        EquipmentType.EzBar => "Barra W",
        EquipmentType.ResistanceBand => "Elástico",
        EquipmentType.CardioMachine => "Aparelho de cardio",
        _ => "Outro"
    };

    public static string ExerciseKind(ExerciseType type) => type switch
    {
        ExerciseType.WeightReps => "Carga e repetições",
        ExerciseType.Bodyweight => "Peso corporal",
        ExerciseType.WeightedBodyweight => "Peso corporal + carga adicional",
        ExerciseType.AssistedBodyweight => "Peso corporal com assistência",
        ExerciseType.Duration => "Duração",
        ExerciseType.Cardio => "Cardio (tempo e distância)",
        _ => type.ToString()
    };

    public static string SetKind(SetType type) => type switch
    {
        SetType.Warmup => "Aquecimento",
        SetType.Preparatory => "Série preparatória",
        SetType.Working => "Série de trabalho",
        SetType.DropSet => "Drop set",
        SetType.BackOff => "Back-off set",
        SetType.Failure => "Série até a falha",
        _ => type.ToString()
    };

    /// <summary>Nome falado da série pelos leitores de tela: "série 2" (de trabalho, pelo selo) ou o tipo ("aquecimento").</summary>
    public static string SetName(SetType type, string badge) => type == SetType.Working
        ? $"série {badge}"
        : SetKind(type).ToLower(Culture);

    /// <summary>Rótulo curto para o selo da série (A, P, D, B, F ou número).</summary>
    public static string SetBadge(SetType type, int workingIndex) => type switch
    {
        SetType.Warmup => "A",
        SetType.Preparatory => "P",
        SetType.DropSet => "D",
        SetType.BackOff => "B",
        SetType.Failure => "F",
        _ => workingIndex.ToString(Culture)
    };

    public static string Status(ProgramStatus status) => status switch
    {
        ProgramStatus.Active => "Ativo",
        ProgramStatus.Inactive => "Inativo",
        ProgramStatus.Archived => "Arquivado",
        _ => status.ToString()
    };

    public static string WeightLabel(ExerciseType type) => type switch
    {
        ExerciseType.WeightedBodyweight => "Carga adicional",
        ExerciseType.AssistedBodyweight => "Assistência",
        _ => "Carga"
    };

    public static string Record(RecordType type, decimal? weightKg, WeightUnit unit) => type switch
    {
        RecordType.MaxWeight => "Maior carga",
        RecordType.MaxRepsAtWeight => weightKg is { } w ? $"Mais repetições com {Weight(w, unit)}" : "Mais repetições com a carga",
        RecordType.MaxSessionVolume => "Maior volume em uma sessão",
        RecordType.MaxEstimatedOneRepMax => "Maior 1RM estimado",
        RecordType.MaxReps => "Mais repetições em uma série",
        RecordType.MaxDuration => "Maior duração",
        RecordType.MaxDistance => "Maior distância",
        _ => type.ToString()
    };

    public static string RecordValue(RecordType type, decimal value, WeightUnit unit) => type switch
    {
        RecordType.MaxWeight or RecordType.MaxEstimatedOneRepMax => Weight(value, unit),
        RecordType.MaxSessionVolume => Volume(value, unit),
        RecordType.MaxRepsAtWeight or RecordType.MaxReps => $"{value:0} rep.",
        RecordType.MaxDuration => Duration((int)value),
        RecordType.MaxDistance => Distance(value),
        _ => value.ToString("0.##", Culture)
    };

    public static readonly string[] WeekDayShort = ["Dom", "Seg", "Ter", "Qua", "Qui", "Sex", "Sáb"];

    /// <summary>Nome do dia por extenso e em minúsculas ("segunda"), para frases e leitores de tela.</summary>
    public static string WeekDayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => "domingo",
        DayOfWeek.Monday => "segunda",
        DayOfWeek.Tuesday => "terça",
        DayOfWeek.Wednesday => "quarta",
        DayOfWeek.Thursday => "quinta",
        DayOfWeek.Friday => "sexta",
        _ => "sábado"
    };

    public static string Days(WeekDays days)
    {
        if (days == WeekDays.None) return "";
        var names = Enumerable.Range(0, 7).Where(i => days.Includes((DayOfWeek)i)).Select(i => WeekDayShort[i]);
        return string.Join(", ", names);
    }

    public static string Number(decimal value) => value.ToString("0.##", Culture);

    /// <summary>Quantidade com singular/plural: Count(1, "série", "séries") → "1 série".</summary>
    public static string Count(int value, string singular, string plural) =>
        $"{value} {(Math.Abs(value) == 1 ? singular : plural)}";

    /// <summary>"a", "a e b", "a, b e c".</summary>
    public static string JoinWithAnd(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " e " + items[^1]
    };

    /// <summary>Diferença com sinal e singular/plural: SignedCount(-1, "série", "séries") → "-1 série".</summary>
    public static string SignedCount(int value, string singular, string plural) =>
        $"{value.ToString("+#;-#;0", Culture)} {(Math.Abs(value) == 1 ? singular : plural)}";

    public static string Weight(decimal kg, WeightUnit unit) =>
        $"{UnitConverter.ToDisplay(kg, unit).ToString("0.##", Culture)} {UnitConverter.Symbol(unit)}";

    /// <summary>Diferença de peso com sinal: "+1,2 kg", "-0,5 kg" ou "0 kg".</summary>
    public static string SignedWeight(decimal kg, WeightUnit unit) =>
        $"{UnitConverter.ToDisplay(kg, unit).ToString("+0.##;-0.##;0", Culture)} {UnitConverter.Symbol(unit)}";

    /// <summary>Porcentagem com uma casa: "18,5%".</summary>
    public static string Percent(decimal value) => $"{value.ToString("0.#", Culture)}%";

    /// <summary>Diferença de porcentagens em pontos percentuais: "-1,2 p.p.".</summary>
    public static string SignedPoints(decimal value) => $"{value.ToString("+0.#;-0.#;0", Culture)} p.p.";

    /// <summary>Perímetro: "82,5 cm".</summary>
    public static string Centimeters(decimal cm) => $"{cm.ToString("0.#", Culture)} cm";

    /// <summary>Variação de perímetro com sinal: "-1,5 cm".</summary>
    public static string SignedCentimeters(decimal cm) => $"{cm.ToString("+0.#;-0.#;0", Culture)} cm";

    /// <summary>Nome do local de uma medida corporal.</summary>
    public static string Site(CircumferenceSite site) => site switch
    {
        CircumferenceSite.Waist => "Cintura",
        CircumferenceSite.Abdomen => "Abdômen",
        CircumferenceSite.Chest => "Peito",
        CircumferenceSite.Hips => "Quadril",
        CircumferenceSite.Neck => "Pescoço",
        CircumferenceSite.LeftArm => "Braço esquerdo",
        CircumferenceSite.RightArm => "Braço direito",
        CircumferenceSite.Forearm => "Antebraço",
        CircumferenceSite.LeftThigh => "Coxa esquerda",
        CircumferenceSite.RightThigh => "Coxa direita",
        CircumferenceSite.LeftCalf => "Panturrilha esquerda",
        CircumferenceSite.RightCalf => "Panturrilha direita",
        _ => "Medida"
    };

    /// <summary>Ângulo de uma foto de evolução.</summary>
    public static string PhotoCategoryName(PhotoCategory category) => category switch
    {
        PhotoCategory.Front => "Frente",
        PhotoCategory.Side => "Lado",
        PhotoCategory.Back => "Costas",
        _ => "Foto"
    };

    public static IReadOnlyList<PhotoCategory> PhotoCategoryChoices { get; } = [PhotoCategory.Front, PhotoCategory.Side, PhotoCategory.Back];

    /// <summary>Intervalo em dias, semanas ou meses aproximados: "12 dias", "3 semanas", "4 meses".</summary>
    public static string DaysSpan(int days) => days switch
    {
        < 0 => DaysSpan(-days),
        < 21 => Count(days, "dia", "dias"),
        < 60 => Count((int)Math.Round(days / 7.0), "semana", "semanas"),
        < 730 => Count((int)Math.Round(days / 30.44), "mês", "meses"),
        _ => Count((int)Math.Round(days / 365.25), "ano", "anos")
    };

    /// <summary>
    /// Origem de um registro de saúde. Nomeia a fonte real do dado (exceção à regra de não citar plataformas:
    /// o registro veio daquela fonte, em qualquer aparelho em que o backup for aberto).
    /// </summary>
    public static string Source(DataSource source) => source switch
    {
        DataSource.Manual => "Manual",
        DataSource.FileImport => "Arquivo",
        DataSource.HealthConnect => "Health Connect",
        DataSource.HealthKit => "Apple Saúde",
        DataSource.SamsungHealth => "Samsung Health",
        _ => "Outra fonte"
    };

    public static string Volume(decimal kg, WeightUnit unit)
    {
        var value = UnitConverter.ToDisplay(kg, unit);
        var symbol = UnitConverter.Symbol(unit);
        return value >= 100000
            ? $"{(value / 1000m).ToString("0.#", Culture)} mil {symbol}"
            : $"{value.ToString("#,0", Culture)} {symbol}";
    }

    public static string Distance(decimal meters) =>
        meters >= 1000 ? $"{(meters / 1000m).ToString("0.##", Culture)} km" : $"{meters.ToString("0", Culture)} m";

    /// <summary>Formata segundos como "45s", "2:30" ou "1h05".</summary>
    public static string Duration(int seconds)
    {
        if (seconds < 0) seconds = 0;
        if (seconds < 60) return $"{seconds}s";
        if (seconds < 3600) return $"{seconds / 60}:{seconds % 60:00}";
        return $"{seconds / 3600}h{(seconds % 3600) / 60:00}";
    }

    /// <summary>Formata como "1h 05min" ou "48min".</summary>
    public static string LongDuration(int seconds)
    {
        var minutes = (int)Math.Round(seconds / 60d);
        return minutes >= 60 ? $"{minutes / 60}h {minutes % 60:00}min" : $"{minutes}min";
    }

    public static string Clock(TimeSpan span) =>
        span.TotalHours >= 1 ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}" : $"{span.Minutes:00}:{span.Seconds:00}";

    public static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", Culture);

    public static string DateLong(DateOnly date) => Capitalize(date.ToString("dddd, d 'de' MMMM 'de' yyyy", Culture));

    public static string DateShort(DateOnly date) => date.ToString("dd MMM", Culture);

    public static string MonthYear(DateOnly date) => Capitalize(date.ToString("MMMM 'de' yyyy", Culture));

    public static string Time(DateTime utc) => utc.ToLocalTime().ToString("HH:mm", Culture);

    public static string Capitalize(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0], Culture) + text[1..];

    /// <summary>Descreve uma série (ex.: "40 kg × 8", "×12", "45s").</summary>
    /// <summary>
    /// Comparação de desempenho dita pelos leitores de tela no lugar das setas (sinal de <c>PerformanceComparer</c>:
    /// positivo é melhor, já considerando os exercícios em que menos carga é melhor).
    /// </summary>
    public static string Performance(int sign) => sign switch
    {
        > 0 => "melhor desempenho",
        < 0 => "desempenho menor",
        _ => "mesmo desempenho"
    };

    public static string SetSummary(ExerciseType type, decimal? weightKg, int? reps, int? durationSeconds, decimal? distance, WeightUnit unit)
    {
        if (ExerciseMetrics.UsesDuration(type))
        {
            var text = durationSeconds is { } d ? Duration(d) : "—";
            if (distance is { } m && m > 0) text += $" · {Distance(m)}";
            return text;
        }
        var repsText = reps is { } r ? r.ToString(Culture) : "—";
        if (!ExerciseMetrics.UsesWeight(type) || weightKg is null)
            return $"× {repsText}";
        var prefix = type == ExerciseType.AssistedBodyweight ? "−" : type == ExerciseType.WeightedBodyweight ? "+" : "";
        return $"{prefix}{Weight(weightKg.Value, unit)} × {repsText}";
    }

    public static string RepsRange(int? min, int? max) => (min, max) switch
    {
        ({ } a, { } b) when a != b => $"{a}–{b}",
        ({ } a, _) => a.ToString(Culture),
        (null, { } b) => b.ToString(Culture),
        _ => "—"
    };
}

/// <summary>Normalização para busca: sem acentos e sem diferenciar maiúsculas/minúsculas.</summary>
public static class SearchNormalizer
{
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var decomposed = value.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    public static bool Matches(string text, string query)
    {
        var terms = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return true;
        var haystack = Normalize(text);
        return terms.All(haystack.Contains);
    }
}
