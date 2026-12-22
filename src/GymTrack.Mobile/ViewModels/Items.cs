using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GymTrack.Application.Models;
using GymTrack.Application.Text;
using GymTrack.Domain.Entities;
using GymTrack.Domain.Enums;
using GymTrack.Mobile.Helpers;

namespace GymTrack.Mobile.ViewModels;

/// <summary>Opção selecionável (chips de filtro, dias da semana, grupos musculares...).</summary>
public sealed partial class ChipItem(string label, int value, bool selected = false) : ObservableObject
{
    public string Label { get; } = label;
    public int Value { get; } = value;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SpokenText))] public partial bool IsSelected { get; set; } = selected;

    /// <summary>Nome lido pelos leitores de tela quando o rótulo é abreviado ("Seg" → "segunda").</summary>
    public string? SpokenLabel { get; set; }

    /// <summary>O que os leitores de tela dizem: o nome e, quando for o caso, que o chip está selecionado.</summary>
    public string SpokenText => IsSelected ? $"{SpokenLabel ?? Label}, selecionado" : SpokenLabel ?? Label;

    /// <summary>Comando executado ao tocar (recebe o próprio chip como parâmetro).</summary>
    public System.Windows.Input.ICommand? TapCommand { get; set; }

    public static ObservableCollection<ChipItem> Create(System.Windows.Input.ICommand command, params (string Label, int Value, bool Selected)[] items) =>
        new(items.Select(i => new ChipItem(i.Label, i.Value, i.Selected) { TapCommand = command }));

    /// <summary>Seleção única dentro do grupo.</summary>
    public static void SelectOnly(IEnumerable<ChipItem> chips, ChipItem selected)
    {
        foreach (var chip in chips) chip.IsSelected = ReferenceEquals(chip, selected);
    }
}

public sealed record TemplateCardItem(
    Guid Id,
    string Name,
    string Subtitle,
    string MuscleText,
    string DaysText,
    bool CanStart,
    bool IsArchived,
    bool IsSuggested)
{
    public bool HasDays => DaysText.Length > 0;

    public static TemplateCardItem From(TemplateOverview t, bool canStart, Guid? suggestedId = null) => new(
        t.Id,
        t.Name,
        t.ExerciseCount == 0 ? "Sem exercícios" : $"{t.ExerciseCount} exercício{(t.ExerciseCount == 1 ? "" : "s")} · ~{t.EstimatedMinutes} min",
        string.Join(" · ", t.MuscleGroupIds.Select(MuscleGroup.NameOf)),
        Labels.Days(t.ScheduledDays),
        canStart && t.ExerciseCount > 0,
        false,
        suggestedId == t.Id);
}

public sealed record SessionCardItem(
    Guid Id,
    string Day,
    string Month,
    string Name,
    string Details,
    string MuscleText,
    string? ProgramName,
    bool IsSample)
{
    public bool HasProgram => !string.IsNullOrEmpty(ProgramName);

    public System.Windows.Input.ICommand? TapCommand { get; init; }

    public static SessionCardItem From(SessionListItem s, WeightUnit unit)
    {
        var parts = new List<string>();
        if (s.DurationSeconds is { } d) parts.Add(Labels.LongDuration(d));
        parts.Add(Labels.Count(s.TotalSets, "série", "séries"));
        if (s.TotalVolumeKg > 0) parts.Add(Labels.Volume(s.TotalVolumeKg, unit));
        return new SessionCardItem(
            s.Id,
            s.Date.Day.ToString("00"),
            s.Date.ToString("MMM", Labels.Culture).TrimEnd('.').ToUpperInvariant(),
            s.Name,
            string.Join(" · ", parts),
            string.Join(" · ", s.MuscleGroupIds.Select(MuscleGroup.NameOf)),
            s.ProgramName,
            s.IsSample);
    }
}

public sealed record RecordItem(string ExerciseName, string Title, string Value, string Detail)
{
    public static RecordItem From(RecordHighlight r, WeightUnit unit)
    {
        var detail = r.PreviousValue is { } previous
            ? $"Antes: {Labels.RecordValue(r.Type, previous, unit)} · {Labels.Date(r.Date)}"
            : Labels.Date(r.Date);
        var value = r.Type == RecordType.MaxWeight && r.Reps is { } reps
            ? $"{Labels.Weight(r.Value, unit)} × {reps}"
            : Labels.RecordValue(r.Type, r.Value, unit);
        return new RecordItem(r.ExerciseName, Labels.Record(r.Type, r.WeightKg, unit), value, detail);
    }
}

public sealed record TrendItem(string Name, string Current, string Change, Color ChangeColor, string Icon)
{
    public static TrendItem From(LoadTrend t, WeightUnit unit)
    {
        var sign = t.ChangePercent is null ? 0 : Math.Sign(t.ChangePercent.Value);
        var change = t.ChangePercent is { } p ? $"{(p > 0 ? "+" : "")}{p.ToString("0.#", Labels.Culture)}%" : "novo";
        var icon = sign > 0 ? Icons.TrendUp : sign < 0 ? Icons.TrendDown : Icons.Equal;
        return new TrendItem(t.Name, Labels.Weight(t.CurrentBestKg, unit), change, Palette.Trend(sign), icon);
    }
}

public sealed partial class ExerciseListItem : ObservableObject
{
    public ExerciseListItem(Exercise e)
    {
        Id = e.Id;
        Name = e.Name;
        Subtitle = $"{MuscleGroup.NameOf(e.PrimaryMuscleGroupId)} · {Labels.Equipment(e.Equipment)}";
        Image = MediaImage.From(e.PrimaryMedia?.Path, e.PrimaryMuscleGroupId);
        IsFavorite = e.IsFavorite;
        IsCustom = e.IsCustom;
        IsArchived = e.IsArchived;
        MuscleGroupId = e.PrimaryMuscleGroupId;
    }

    public Guid Id { get; }
    public string Name { get; }
    public string Subtitle { get; }
    public ImageSource Image { get; }
    public bool IsCustom { get; }
    public bool IsArchived { get; }
    public int MuscleGroupId { get; }
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

public sealed record StatItem(string Label, string Value, string Icon);
