using System.Runtime.CompilerServices;
using GymTrack.Application.Abstractions;

namespace GymTrack.Application.Common;

/// <summary>
/// Troca para uma thread de segundo plano.
/// <para>
/// O provedor SQLite executa as operações "assíncronas" do EF Core de forma síncrona. Sem esta troca, consultas,
/// gravações e cálculos dos serviços rodariam na thread de interface (travando animações e toques).
/// Depois de <c>await Background.Switch()</c> (ou de <see cref="UnitOfWorkFactoryExtensions.CreateAsync"/>), o
/// restante do método do serviço continua no pool de threads; quem chamou (o ViewModel) continua retomando na
/// thread de interface ao receber o resultado, pois o próprio <c>await</c> do ViewModel captura esse contexto.
/// </para>
/// </summary>
public static class Background
{
    /// <summary>Uso: <c>await Background.Switch();</c></summary>
    public static BackgroundSwitch Switch() => default;

    /// <summary>Verdadeiro quando já não há contexto de sincronização (pool de threads, testes sem contexto).</summary>
    internal static bool IsOnBackgroundThread =>
        SynchronizationContext.Current is null && TaskScheduler.Current == TaskScheduler.Default;

    internal static void Queue(Action continuation) =>
        ThreadPool.QueueUserWorkItem(static c => ((Action)c!).Invoke(), continuation);

    internal static void UnsafeQueue(Action continuation) =>
        ThreadPool.UnsafeQueueUserWorkItem(static c => ((Action)c!).Invoke(), continuation);
}

/// <summary>Awaitable de <see cref="Background.Switch"/>.</summary>
public readonly struct BackgroundSwitch : ICriticalNotifyCompletion
{
    public BackgroundSwitch GetAwaiter() => this;
    public bool IsCompleted => Background.IsOnBackgroundThread;
    public void GetResult() { }
    public void OnCompleted(Action continuation) => Background.Queue(continuation);
    public void UnsafeOnCompleted(Action continuation) => Background.UnsafeQueue(continuation);
}

public static class UnitOfWorkFactoryExtensions
{
    /// <summary>
    /// Cria a unidade de trabalho já em segundo plano: <c>await using var uow = await uowFactory.CreateAsync();</c>.
    /// Retorna um awaitable próprio (e não uma Task) justamente para que o método chamador continue no pool de threads.
    /// </summary>
    public static UnitOfWorkCreation CreateAsync(this IUnitOfWorkFactory factory) => new(factory, null);

    /// <summary>Como <see cref="CreateAsync(IUnitOfWorkFactory)"/>, para um perfil específico (veja <see cref="IUnitOfWorkFactory.CreateForProfile"/>).</summary>
    public static UnitOfWorkCreation CreateForProfileAsync(this IUnitOfWorkFactory factory, Guid profileId) => new(factory, profileId);
}

/// <summary>Awaitable de <see cref="UnitOfWorkFactoryExtensions.CreateAsync"/>.</summary>
public readonly struct UnitOfWorkCreation : ICriticalNotifyCompletion
{
    private readonly IUnitOfWorkFactory _factory;
    private readonly Guid? _profileId;

    internal UnitOfWorkCreation(IUnitOfWorkFactory factory, Guid? profileId)
    {
        _factory = factory;
        _profileId = profileId;
    }

    public UnitOfWorkCreation GetAwaiter() => this;
    public bool IsCompleted => Background.IsOnBackgroundThread;
    public IUnitOfWork GetResult() => _profileId is { } id ? _factory.CreateForProfile(id) : _factory.Create();
    public void OnCompleted(Action continuation) => Background.Queue(continuation);
    public void UnsafeOnCompleted(Action continuation) => Background.UnsafeQueue(continuation);
}
