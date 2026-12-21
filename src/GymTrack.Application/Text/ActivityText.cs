using GymTrack.Application.Models;
using GymTrack.Application.Services;
using GymTrack.Domain.Enums;

namespace GymTrack.Application.Text;

/// <summary>Textos da atividade diária, das atividades físicas e das importações (iguais no celular e no computador).</summary>
public static class ActivityText
{
    public static string MetricName(DailyMetric metric) => metric switch
    {
        DailyMetric.Steps => "Passos",
        DailyMetric.Distance => "Distância",
        DailyMetric.ActiveEnergy => "Energia ativa",
        DailyMetric.RestingHeartRate => "FC de repouso",
        DailyMetric.AverageHeartRate => "FC média",
        _ => metric.ToString()
    };

    /// <summary>Valor com unidade: "8.532 passos", "5,2 km", "320 kcal", "62 bpm".</summary>
    public static string Value(DailyMetric metric, decimal value) => metric switch
    {
        DailyMetric.Steps => Steps(value),
        DailyMetric.Distance => Kilometers(value),
        DailyMetric.ActiveEnergy => Kcal(value),
        DailyMetric.RestingHeartRate or DailyMetric.AverageHeartRate => Bpm(value),
        _ => Labels.Number(value)
    };

    public static string Steps(decimal steps) => $"{Labels.Integer((int)steps)} {(steps == 1 ? "passo" : "passos")}";

    /// <summary>Distância em km com até 2 casas ("5,25 km"); recebe metros.</summary>
    public static string Kilometers(decimal meters) => $"{(meters / 1000m).ToString("0.##", Labels.Culture)} km";

    public static string Kcal(decimal kcal) => $"{Labels.Integer((int)Math.Round(kcal))} kcal";

    public static string Bpm(decimal bpm) => $"{Labels.Integer((int)Math.Round(bpm))} bpm";

    public static string KindName(ActivityKind kind) => kind switch
    {
        ActivityKind.Walking => "Caminhada",
        ActivityKind.Running => "Corrida",
        ActivityKind.Cycling => "Ciclismo",
        ActivityKind.Swimming => "Natação",
        ActivityKind.Hiking => "Trilha",
        ActivityKind.StrengthTraining => "Musculação",
        ActivityKind.Yoga => "Yoga",
        ActivityKind.Pilates => "Pilates",
        ActivityKind.Dancing => "Dança",
        ActivityKind.Elliptical => "Elíptico",
        ActivityKind.Rowing => "Remo",
        ActivityKind.StairClimbing => "Escada",
        ActivityKind.Sports => "Esporte",
        ActivityKind.Hiit => "HIIT",
        ActivityKind.MartialArts => "Lutas",
        ActivityKind.Stretching => "Alongamento",
        _ => "Outra atividade"
    };

    /// <summary>Tipos na ordem das listas de escolha (os mais comuns primeiro).</summary>
    public static IReadOnlyList<ActivityKind> KindChoices { get; } =
    [
        ActivityKind.Walking, ActivityKind.Running, ActivityKind.Cycling, ActivityKind.Swimming, ActivityKind.Hiking,
        ActivityKind.Elliptical, ActivityKind.Rowing, ActivityKind.StairClimbing, ActivityKind.Hiit, ActivityKind.Sports,
        ActivityKind.Dancing, ActivityKind.MartialArts, ActivityKind.Yoga, ActivityKind.Pilates, ActivityKind.Stretching,
        ActivityKind.StrengthTraining, ActivityKind.Other
    ];

    /// <summary>Título da atividade: o informado ou o nome do tipo.</summary>
    public static string Title(ActivitySessionItem s) => string.IsNullOrWhiteSpace(s.Title) ? KindName(s.Kind) : s.Title!;

    /// <summary>"32min · 5,2 km · 320 kcal · 140 bpm".</summary>
    public static string SessionDetails(ActivitySessionItem s)
    {
        var parts = new List<string> { Labels.LongDuration((int)s.Duration.TotalSeconds) };
        if (s.DistanceMeters is { } m && m > 0) parts.Add(Kilometers(m));
        if (s.ActiveEnergyKcal is { } kcal && kcal > 0) parts.Add(Kcal(kcal));
        if (s.Steps is { } steps && steps > 0) parts.Add(Steps(steps));
        if (s.AverageHeartRate is { } hr) parts.Add($"{Bpm(hr)} de média");
        return string.Join(" · ", parts);
    }

    /// <summary>"Health Connect · Samsung Health", "Arquivo · atividade.csv" ou "Digitado".</summary>
    public static string SourceLabel(DataSource source, string? origin)
    {
        var name = source == DataSource.Manual ? "Digitado" : Labels.Source(source);
        return string.IsNullOrWhiteSpace(origin) || origin == name ? name : $"{name} · {origin}";
    }

    public static string CategoryName(HealthDataCategory category) => category switch
    {
        HealthDataCategory.Steps => "Passos",
        HealthDataCategory.Distance => "Distância",
        HealthDataCategory.ActiveEnergy => "Energia ativa",
        HealthDataCategory.Exercise => "Exercícios (caminhadas, corridas, pedaladas…)",
        HealthDataCategory.Weight => "Peso",
        HealthDataCategory.BodyComposition => "Gordura corporal e massa magra",
        HealthDataCategory.HeartRate => "Frequência cardíaca (média e de repouso)",
        _ => category.ToString()
    };

    /// <summary>Categorias individuais na ordem de exibição.</summary>
    public static IReadOnlyList<HealthDataCategory> CategoryOrder { get; } =
    [
        HealthDataCategory.Steps, HealthDataCategory.Distance, HealthDataCategory.ActiveEnergy, HealthDataCategory.Exercise,
        HealthDataCategory.Weight, HealthDataCategory.BodyComposition, HealthDataCategory.HeartRate
    ];

    /// <summary>"passos, distância e peso" (minúsculas, para frases).</summary>
    public static string CategoryList(HealthDataCategory categories)
    {
        var names = CategoryOrder.Where(c => (categories & c) != 0).Select(c => ShortCategoryName(c)).ToList();
        return names.Count == 0 ? "nenhuma" : Labels.JoinWithAnd(names);
    }

    private static string ShortCategoryName(HealthDataCategory category) => category switch
    {
        HealthDataCategory.Steps => "passos",
        HealthDataCategory.Distance => "distância",
        HealthDataCategory.ActiveEnergy => "energia ativa",
        HealthDataCategory.Exercise => "exercícios",
        HealthDataCategory.Weight => "peso",
        HealthDataCategory.BodyComposition => "composição corporal",
        HealthDataCategory.HeartRate => "frequência cardíaca",
        _ => category.ToString()
    };

    public const string PolicyExplanation =
        "Cada dia mostra um único valor por métrica: o digitado aqui vence; sem ele, vale o da plataforma de saúde; " +
        "sem os dois, o do arquivo importado. Fontes diferentes nunca são somadas, e todas continuam guardadas.";

    public const string EnergyExplanation =
        "Energia ativa é o gasto além do metabolismo de repouso, como medido pelo relógio ou pelo celular. " +
        "É uma estimativa do aparelho de origem, não uma medição direta.";

    public const string FileFormatHelp =
        "Arquivo CSV com uma linha por dia e as colunas Data (dd/mm/aaaa ou aaaa-mm-dd), Passos, Distância (km), " +
        "Energia ativa (kcal), FC de repouso (bpm) e FC média (bpm); colunas ausentes são ignoradas. " +
        "O CSV de atividade exportado pelo GymTrack serve de modelo. Importar de novo um dia substitui o valor " +
        "que veio de arquivo, sem somar.";

    public static string ImportKindName(ImportKind kind) => kind switch
    {
        ImportKind.Refresh => "Atualização",
        ImportKind.History => "Histórico",
        ImportKind.File => "Arquivo",
        _ => kind.ToString()
    };

    public static string ImportStatusName(ImportStatus status) => status switch
    {
        ImportStatus.Succeeded => "concluída",
        ImportStatus.Partial => "parcial",
        ImportStatus.Failed => "falhou",
        _ => status.ToString()
    };

    /// <summary>"3 novos, 2 atualizados, 1 removido" ou "nada mudou".</summary>
    public static string Changes(int added, int updated, int removed, int skipped)
    {
        var parts = new List<string>();
        if (added > 0) parts.Add(Labels.Count(added, "novo", "novos"));
        if (updated > 0) parts.Add(Labels.Count(updated, "atualizado", "atualizados"));
        if (removed > 0) parts.Add(Labels.Count(removed, "removido", "removidos"));
        if (skipped > 0) parts.Add(Labels.Count(skipped, "ignorado", "ignorados"));
        return parts.Count == 0 ? "nada mudou" : string.Join(", ", parts);
    }

    /// <summary>Título da linha do registro: "Atualização concluída · Health Connect".</summary>
    public static string LogTitle(ImportLogItem item) =>
        $"{ImportKindName(item.Kind)} {ImportStatusName(item.Status)} · {(item.Kind == ImportKind.File && item.Origin is { } file ? file : Labels.Source(item.Source))}";

    /// <summary>Detalhe da linha do registro: quando, período e o que mudou.</summary>
    public static string LogDetails(ImportLogItem item)
    {
        var parts = new List<string> { $"{Labels.Date(DateOnly.FromDateTime(item.StartedAt.ToLocalTime()))} {Labels.Time(item.StartedAt)}" };
        if (item.From is { } from && item.To is { } to)
            parts.Add(from == to ? Labels.Date(from) : $"{Labels.Date(from)} a {Labels.Date(to)}");
        parts.Add(Changes(item.Added, item.Updated, item.Removed, item.Skipped));
        return string.Join(" · ", parts);
    }

    /// <summary>Resumo de uma importação para o aviso ao terminar.</summary>
    public static string ResultSummary(ImportResult r)
    {
        var text = r.Status switch
        {
            ImportStatus.Failed => "A importação falhou.",
            ImportStatus.Partial => $"Importação parcial: {Changes(r.Added, r.Updated, r.Removed, r.Skipped)}.",
            _ => $"Importação concluída: {Changes(r.Added, r.Updated, r.Removed, r.Skipped)}."
        };
        if (r.From is { } from && r.To is { } to) text += $" Período: {Labels.Date(from)} a {Labels.Date(to)}.";
        if (r.Issues.Count > 0) text += "\n\n" + string.Join("\n", r.Issues);
        return text;
    }

    // ---------- Integrações ----------

    public static string LinkStateTitle(HealthLinkState state) => state switch
    {
        HealthLinkState.Unavailable => "Indisponível",
        HealthLinkState.NotConnected => "Desligado",
        HealthLinkState.Connected => "Ligado a este perfil",
        HealthLinkState.ConnectedElsewhere => "Ligado em outro aparelho",
        HealthLinkState.OtherProfile => "Ligado a outro perfil",
        _ => state.ToString()
    };

    public static string LinkStateText(HealthIntegrationStatus s) => s.State switch
    {
        HealthLinkState.Unavailable => s.UnavailableReason ?? $"O {s.ProviderName} não está disponível neste aparelho.",
        HealthLinkState.NotConnected =>
            $"Escolha o que o GymTrack pode ler do {s.ProviderName} para este perfil. O sistema pede a permissão de cada categoria, " +
            $"e você pode retirá-las quando quiser. Nada é gravado no {s.ProviderName}.",
        HealthLinkState.Connected =>
            $"A atividade é atualizada ao abrir o app e ao voltar a ele (no máximo a cada {HealthSyncService.MinimumInterval.TotalMinutes:0} minutos), " +
            "sempre neste perfil.",
        HealthLinkState.ConnectedElsewhere =>
            $"Este perfil foi ligado ao {s.ProviderName} em outro aparelho (por exemplo, antes de restaurar um backup). Ligue de novo aqui " +
            "para continuar importando; o que já foi importado continua guardado.",
        HealthLinkState.OtherProfile =>
            $"O {s.ProviderName} deste aparelho está ligado ao perfil “{s.OtherProfileName}”. Os dados de saúde do aparelho são de uma " +
            "pessoa só: para ligar a este perfil, desligue a integração naquele.",
        _ => ""
    };

    /// <summary>"Última atualização: 20/12/2026 08:15."</summary>
    public static string LastSync(HealthIntegrationStatus s)
    {
        static string When(DateTime utc) => $"{Labels.Date(DateOnly.FromDateTime(utc.ToLocalTime()))} {Labels.Time(utc)}";
        if (s.LastSyncAt is not { } last) return "Ainda não atualizado neste aparelho.";
        var text = $"Última atualização: {When(last)}";
        if (s.LastSuccessAt is { } success && success != last) text += $" (a última completa foi em {When(success)})";
        else if (s.LastSuccessAt is null) text += " (ainda sem uma leitura completa)";
        return text + ".";
    }

    public static string HistoryText(HealthIntegrationStatus s) =>
        !s.SupportsHistoryAccess
            ? $"Neste aparelho, o {s.ProviderName} só permite ler a partir de 30 dias antes da primeira permissão, e esse período já entra pelas atualizações."
            : s.HistoryFrom is { } from
                ? $"Histórico importado desde {Labels.Date(from)}. Você pode importar um período mais antigo."
                : $"As atualizações leem os últimos {HealthSyncService.RefreshDays} dias. Para trazer dados mais antigos, importe o histórico" +
                  (s.HasHistoryAccess ? "." : ": o sistema pede uma permissão a mais.");

    /// <summary>Períodos oferecidos para importar o histórico (anos para trás).</summary>
    public static IReadOnlyList<(string Label, int Years)> HistoryPeriods { get; } =
    [
        ("Último ano", 1), ("Últimos 2 anos", 2), ("Últimos 5 anos", 5)
    ];

    /// <summary>"312 dias de atividade, 45 atividades físicas e 20 registros corporais".</summary>
    public static string ImportedCounts(ImportedDataCounts c)
    {
        var parts = new List<string>();
        if (c.PlatformDays > 0) parts.Add(Labels.Count(c.PlatformDays, "dia de atividade", "dias de atividade"));
        if (c.PlatformSessions > 0) parts.Add(Labels.Count(c.PlatformSessions, "atividade física", "atividades físicas"));
        if (c.PlatformBodyRecords > 0) parts.Add(Labels.Count(c.PlatformBodyRecords, "registro corporal", "registros corporais"));
        return parts.Count == 0 ? "Nenhum dado importado." : Labels.JoinWithAnd(parts);
    }

    /// <summary>Andamento do histórico (lido do mais recente para o mais antigo): "Lido até 01/03/2025 · 4 de 12 partes".</summary>
    public static string HistoryProgress(HealthImportProgress p) =>
        $"Lido até {Labels.Date(p.From)} · {p.Done} de {Labels.Count(p.Total, "parte", "partes")}";

    /// <summary>Atividade importada que coincide com um treino registrado no GymTrack.</summary>
    public static string Overlap(string workout) =>
        $"Mesmo horário do treino “{workout}” registrado no GymTrack: o gasto desse período pode já estar na energia ativa do dia.";
}

/// <summary>Textos de privacidade das plataformas de saúde (tela de privacidade e justificativa pedida pelo sistema).</summary>
public static class HealthPrivacyText
{
    public const string Title = "Privacidade dos dados de saúde";

    public static IReadOnlyList<(string Heading, string Body)> Sections(string platform) =>
    [
        ("O que o GymTrack lê",
         $"Com a sua permissão, o GymTrack lê do {platform} só as categorias que você escolher: passos, distância, energia ativa, " +
         "exercícios (caminhadas, corridas, pedaladas…), peso, gordura corporal, massa magra e frequência cardíaca. " +
         $"O app não grava nem altera nada no {platform}."),
        ("Para que os dados são usados",
         "Para mostrar a sua atividade diária, as metas de passos, a evolução do peso e da composição corporal, o histórico " +
         "de atividades físicas e o gasto de energia estimado no balanço energético, no perfil que você ligou. " +
         "Nada é usado para publicidade, venda de dados ou perfis de consumo."),
        ("Onde os dados ficam",
         "Os dados importados ficam só no banco de dados do GymTrack neste aparelho, no perfil ligado. O app não tem servidor, " +
         "conta online, anúncios nem telemetria, e não pede acesso à internet. Os dados só saem do aparelho nos backups e " +
         "arquivos CSV que você mesmo gerar e compartilhar."),
        ("Controle",
         $"Você escolhe as categorias e pode retirar as permissões a qualquer momento nas configurações do {platform}. " +
         "Ao desligar a integração, você decide se os dados já importados ficam ou são apagados do GymTrack. " +
         "Excluir o perfil apaga também os dados importados para ele."),
        ("Histórico",
         $"Sem a permissão de histórico, o {platform} permite ler os dados a partir de 30 dias antes da primeira permissão. " +
         "A permissão de histórico só é pedida quando você escolhe “Importar histórico”."),
        ("Não é um dispositivo médico",
         "O GymTrack não é um dispositivo médico e não diagnostica, trata, cura nem previne doenças. Passos, energia ativa e " +
         "frequência cardíaca são medições e estimativas dos aparelhos de origem. Para decisões sobre a sua saúde, " +
         "consulte um profissional de saúde.")
    ];

    /// <summary>Texto corrido (para a tela nativa de justificativa do sistema).</summary>
    public static string Plain(string platform) =>
        string.Join("\n\n", Sections(platform).Select(s => $"{s.Heading}\n{s.Body}"));
}
