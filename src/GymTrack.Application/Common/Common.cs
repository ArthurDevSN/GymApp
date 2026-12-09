using GymTrack.Domain.Entities;

namespace GymTrack.Application.Common;

/// <summary>Erro de validação com mensagens em português, prontas para exibir ao usuário.</summary>
public sealed class ValidationException(IReadOnlyList<string> errors)
    : Exception(string.Join(Environment.NewLine, errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

public sealed class NotFoundException(string message) : Exception(message);

public sealed class ActiveSessionExistsException(Guid sessionId)
    : Exception("Já existe um treino em andamento. Finalize ou descarte-o antes de iniciar outro.")
{
    public Guid SessionId { get; } = sessionId;
}

public sealed class BackupValidationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Acumula erros de validação e lança <see cref="ValidationException"/>.</summary>
public sealed class Validator
{
    private readonly List<string> _errors = [];

    public Validator Required(string? value, string field, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            _errors.Add($"{field} é obrigatório.");
        else if (value.Trim().Length > maxLength)
            _errors.Add($"{field} deve ter no máximo {maxLength} caracteres.");
        return this;
    }

    public Validator MaxLength(string? value, string field, int maxLength)
    {
        if (value is not null && value.Trim().Length > maxLength)
            _errors.Add($"{field} deve ter no máximo {maxLength} caracteres.");
        return this;
    }

    public Validator Range(decimal? value, string field, decimal min, decimal max)
    {
        if (value is { } v && (v < min || v > max))
            _errors.Add($"{field} deve estar entre {min:0.##} e {max:0.##}.");
        return this;
    }

    public Validator Range(int? value, string field, int min, int max)
    {
        if (value is { } v && (v < min || v > max))
            _errors.Add($"{field} deve estar entre {min} e {max}.");
        return this;
    }

    public Validator Must(bool condition, string message)
    {
        if (!condition) _errors.Add(message);
        return this;
    }

    public void ThrowIfInvalid()
    {
        if (_errors.Count > 0) throw new ValidationException(_errors);
    }
}

/// <summary>Convenções de caminhos de mídia (relativos à pasta de mídia do app).</summary>
public static class MediaPaths
{
    public const string BundledFolder = "bundled";
    public const string UserFolder = "user";

    public static string PlaceholderFor(int muscleGroupId) => $"{BundledFolder}/placeholder-{MuscleGroup.CodeOf(muscleGroupId)}.png";

    public static IEnumerable<string> AllPlaceholders => MuscleGroup.Defaults.Select(g => PlaceholderFor(g.Id));

    public static bool IsUserMedia(string relativePath) =>
        relativePath.Replace('\\', '/').StartsWith(UserFolder + "/", StringComparison.OrdinalIgnoreCase);
}

internal static class StringExtensions
{
    public static string? NullIfBlank(this string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
