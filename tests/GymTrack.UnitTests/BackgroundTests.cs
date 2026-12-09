using GymTrack.Application.Common;

namespace GymTrack.UnitTests;

public class BackgroundTests
{
    [Fact]
    public async Task Switch_leaves_the_calling_synchronization_context()
    {
        var result = new TaskCompletionSource<(bool HadContext, bool OnPoolWithoutContext)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var uiLikeThread = new Thread(() =>
        {
            // Simula a thread de interface: há um contexto de sincronização ativo.
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            _ = RunAsync();

            async Task RunAsync()
            {
                var hadContext = SynchronizationContext.Current is not null;
                await Background.Switch();
                result.SetResult((hadContext, SynchronizationContext.Current is null && Thread.CurrentThread.IsThreadPoolThread));
            }
        });
        uiLikeThread.Start();

        var (hadContext, onPool) = await result.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(hadContext);
        Assert.True(onPool);
    }

    [Fact]
    public async Task Switch_is_immediate_when_already_in_background()
    {
        var completed = await Task.Run(() => Background.Switch().IsCompleted);
        Assert.True(completed);
    }
}
