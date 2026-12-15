using System.Runtime.CompilerServices;

namespace Snapario.Core;

/// <summary>
/// The thread the store lives on. Work that runs on the thread pool comes back through it, so
/// the store's own state is only touched from one place. With no context (a test, a console
/// program) the work simply carries on where it is.
/// </summary>
internal sealed class UiContext
{
    readonly SynchronizationContext? context;
    readonly object gate = new();
    readonly HashSet<Task> pending = [];

    public UiContext(SynchronizationContext? context) => this.context = context;

    /// <summary>Runs the action on the store's thread, or now when there is none.</summary>
    public void Post(Action action)
    {
        if (context is null) action();
        else context.Post(_ => action(), null);
    }

    /// <summary>
    /// Await this to go on from the store's thread. Not ConfigureAwait: a continuation that is
    /// told not to capture a context is not run on one, and this is how to ask for one.
    /// </summary>
    public Switcher Switch() => new(context, always: false);

    /// <summary>Hands the thread back once, so what called goes on first, as a Swift Task does, and goes on from the store's thread.</summary>
    public Switcher Yield() => new(context, always: true);

    /// <summary>What <c>await</c> takes: continues on the store's thread.</summary>
    public readonly struct Switcher(SynchronizationContext? context, bool always) : INotifyCompletion
    {
        public Switcher GetAwaiter() => this;

        public bool IsCompleted => !always && (context is null || SynchronizationContext.Current == context);

        public void OnCompleted(Action continuation)
        {
            if (context is null) ThreadPool.UnsafeQueueUserWorkItem(_ => continuation(), null);
            else context.Post(_ => continuation(), null);
        }

        public void GetResult() { }
    }

    /// <summary>Keeps count of work under way, so a test can wait for it. A failure is not the caller's to see.</summary>
    public Task Track(Task task)
    {
        lock (gate) pending.Add(task);
        task.ContinueWith(t =>
        {
            _ = t.Exception;
            lock (gate) pending.Remove(t);
        }, TaskScheduler.Default);
        return task;
    }

    /// <summary>Completes when all tracked work is done, including work it started in turn.</summary>
    public async Task Idle()
    {
        while (true)
        {
            Task[] now;
            lock (gate) now = pending.Where(t => !t.IsCompleted).ToArray();
            if (now.Length == 0)
            {
                // Let the continuations that remove finished tasks run.
                await Task.Yield();
                lock (gate) if (!pending.Any(t => !t.IsCompleted)) return;
                continue;
            }
            try { await Task.WhenAll(now).ConfigureAwait(false); } catch { /* reported where it was started */ }
        }
    }
}
