using AgentX.App.Services;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services;

/// <summary>
/// Two threads stand for two processes: the right to run belongs to a thread, and Windows takes it
/// back when the thread ends, as it does when a process ends.
/// </summary>
public sealed class SingleInstanceTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public void ASecondCopy_HasTheFirstShowItsWindow_AndDoesNotRun()
    {
        using var first = new RunningCopy(_folder);
        var shown = 0;
        first.Instance.OnStartedAgain(() =>
        {
            Interlocked.Increment(ref shown);
            first.Instance.WindowShown();
        });

        using var second = new SingleInstance(_folder);

        second.TryStart(Long).Should().BeFalse();
        second.TryStart(Long).Should().BeFalse("every further start asks again");
        shown.Should().Be(2);
    }

    [Fact]
    public async Task ACopyStartedWhileTheFirstOneCloses_RunsOnceItHasEnded()
    {
        var first = new RunningCopy(_folder);
        using var asked = new ManualResetEventSlim();
        first.Instance.OnStartedAgain(asked.Set);
        using var second = new SingleInstance(_folder);

        var start = Task.Run(() => second.TryStart(Long));
        asked.Wait(Long).Should().BeTrue();
        start.IsCompleted.Should().BeFalse("the first one still runs and has not answered");
        first.Dispose();

        (await start).Should().BeTrue();
    }

    [Fact]
    public void ACopyThatGetsNoAnswer_DoesNotRun()
    {
        using var first = new RunningCopy(_folder);
        using var second = new SingleInstance(_folder);

        second.TryStart(TimeSpan.FromMilliseconds(50)).Should().BeFalse();
    }

    [Fact]
    public void AnotherDataFolder_HasItsOwnCopy()
    {
        using var first = new RunningCopy(_folder);
        using var other = new SingleInstance(_folder + "-other");

        other.TryStart(TimeSpan.Zero).Should().BeTrue();
    }

    /// <summary>A copy that runs until it is disposed.</summary>
    private sealed class RunningCopy : IDisposable
    {
        private readonly ManualResetEventSlim _end = new();
        private readonly Thread _process;

        public RunningCopy(string folder)
        {
            Instance = new SingleInstance(folder);
            using var started = new ManualResetEventSlim();
            _process = new Thread(() =>
            {
                Instance.TryStart(TimeSpan.Zero).Should().BeTrue();
                started.Set();
                _end.Wait();
            });
            _process.Start();
            started.Wait();
        }

        public SingleInstance Instance { get; }

        public void Dispose()
        {
            _end.Set();
            _process.Join();
            Instance.Dispose();
            _end.Dispose();
        }
    }
}
