namespace GymTrack.Domain.Common;

/// <summary>Entidade com identificador GUID (v7, ordenado por tempo) — facilita backup, restauração e futura sincronização.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = NewId();

    public static Guid NewId() => Guid.CreateVersion7();
}

/// <summary>Violação de regra de negócio do domínio. A mensagem é exibida ao usuário.</summary>
public sealed class DomainException(string message) : Exception(message);
