using GymTrack.Domain.Common;
using GymTrack.Domain.Enums;

namespace GymTrack.Domain.Entities;

/// <summary>
/// Recorde pessoal atual (dado derivado do histórico — sempre pode ser recalculado).
/// <see cref="PreviousValue"/> é o melhor valor antes deste recorde (nulo = primeira marca registrada).
/// </summary>
public sealed class PersonalRecord : Entity, IProfileOwned
{
    public Guid ProfileId { get; set; }
    public Guid ExerciseId { get; set; }
    public RecordType RecordType { get; set; }
    public decimal Value { get; set; }
    public decimal? WeightKg { get; set; }
    public int? Reps { get; set; }
    public decimal? PreviousValue { get; set; }
    public Guid SessionId { get; set; }
    public Guid? SetId { get; set; }
    public DateOnly SessionDate { get; set; }
    public DateTime AchievedAt { get; set; }

    public bool IsImprovement => PreviousValue.HasValue;
}
