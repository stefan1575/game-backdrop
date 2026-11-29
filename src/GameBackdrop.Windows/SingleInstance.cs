using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using GameBackdrop.Core.Startup;

namespace GameBackdrop.Windows;

/// <summary>
/// One copy of the app per user session and settings scope, so two copies never fight over a game
/// window: a named mutex, held from start to quit, says which copy runs, a named event lets a
/// second launch ask that copy to open its list window before the second one exits, and another
/// lets <c>--uninstall</c> ask it to quit. A run with its own <c>--settings</c> file has its own
/// three names, so a test copy runs beside the real one and never signals it. A copy that takes over from
/// a running one (the restart as administrator) waits for that copy to quit, and so to put its
/// games back, before it touches any window. Dispose it on the thread that claimed it.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string MutexName = @"Local\GameBackdrop.SingleInstance";
    public const string OpenListEventName = @"Local\GameBackdrop.OpenList";

    private readonly EventWaitHandle _openList;
    private readonly EventWaitHandle _quit;
    private readonly Mutex _mutex;
    private bool _disposed;

    private SingleInstance(EventWaitHandle openList, EventWaitHandle quit, Mutex mutex)
    {
        _openList = openList;
        _quit = quit;
        _mutex = mutex;
    }

    /// <summary>
    /// Become the running copy, or return null when another copy runs. A normal launch
    /// (<paramref name="waitForRunningCopy"/> zero) doesn't wait: it asks the running copy to open
    /// its list window. A takeover waits up to <paramref name="waitForRunningCopy"/> for the
    /// running copy to quit, and asks it nothing.
    /// </summary>
    /// <param name="customSettings">This copy's <c>--settings</c> file, or null for the real app.</param>
    public static SingleInstance? Claim(TimeSpan waitForRunningCopy, string? customSettings) =>
        Claim(MutexNameFor(customSettings), OpenListEventNameFor(customSettings), QuitEventNameFor(customSettings), waitForRunningCopy);

    /// <inheritdoc cref="Claim(TimeSpan, string?)"/>
    /// <param name="mutexName">The mutex's name (tests use their own).</param>
    /// <param name="openListEventName">The open-list event's name (tests use their own).</param>
    /// <remarks>The quit signal is <paramref name="mutexName"/><c>.Quit</c>.</remarks>
    public static SingleInstance? Claim(string mutexName, string openListEventName, TimeSpan waitForRunningCopy) =>
        Claim(mutexName, openListEventName, mutexName + ".Quit", waitForRunningCopy);

    /// <inheritdoc cref="Claim(string, string, TimeSpan)"/>
    /// <param name="quitEventName">This copy's quit signal.</param>
    public static SingleInstance? Claim(string mutexName, string openListEventName, string quitEventName, TimeSpan waitForRunningCopy)
    {
        // The events come first: once the mutex exists, so do the running copy's events, so a
        // second launch's or an uninstall's signal always has somewhere to go. A copy running as
        // administrator makes them with an administrators-only DACL, which a normal copy can't
        // open: that copy runs, and this one can't reach it, so it just exits.
        // Each handle is closed in the finally unless the claimed copy took it (set to null).
        EventWaitHandle? openList = null;
        EventWaitHandle? quit = null;
        Mutex? mutex = null;
        try
        {
            openList = TryOpen(() => new EventWaitHandle(false, EventResetMode.AutoReset, openListEventName));
            if (openList is null) return null;
            quit = TryOpen(() => new EventWaitHandle(false, EventResetMode.AutoReset, quitEventName));
            if (quit is null) return null;
            mutex = TryOpen(() => new Mutex(initiallyOwned: false, mutexName));
            if (mutex is null) return null;
            if (Acquire(mutex, waitForRunningCopy))
            {
                var claimed = new SingleInstance(openList, quit, mutex);
                openList = null;
                quit = null;
                mutex = null;
                return claimed;
            }

            mutex.Dispose();
            mutex = null;
            quit.Dispose();
            quit = null;
            if (waitForRunningCopy == TimeSpan.Zero)
            {
                // This launch was the user's last input, so it may hand the foreground on: the running
                // copy's list window can then come to the front instead of flashing in the taskbar.
                AllowSetForegroundWindow(ASFW_ANY);
                openList.Set();
            }
            return null;
        }
        finally
        {
            mutex?.Dispose();
            quit?.Dispose();
            openList?.Dispose();
        }
    }

    /// <summary>The mutex of a settings scope: <see cref="MutexName"/> for the real app (<paramref name="customSettings"/> null).</summary>
    public static string MutexNameFor(string? customSettings) => Scoped(MutexName, customSettings);

    /// <summary>The open-list signal of a settings scope: <see cref="OpenListEventName"/> for the real app.</summary>
    public static string OpenListEventNameFor(string? customSettings) => Scoped(OpenListEventName, customSettings);

    /// <summary>
    /// The quit signal of a settings scope: a run with its own <c>--settings</c> file has a quit
    /// signal of its own, derived from that path, so its <c>--uninstall</c> never quits the real app.
    /// </summary>
    public static string QuitEventNameFor(string? customSettings) => Scoped(@"Local\GameBackdrop.Quit", customSettings);

    /// <summary><paramref name="name"/> itself for the real app; for a <c>--settings</c> file, a name derived from its path.</summary>
    private static string Scoped(string name, string? customSettings)
    {
        if (customSettings is null) return name;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(customSettings.ToUpperInvariant()));
        return $"{name}.test-{Convert.ToHexString(hash, 0, 4)}";
    }

    /// <summary>
    /// Ask the running copy with this quit signal to quit. Only signals: wait for it to go with
    /// <see cref="Claim(string, string, string, TimeSpan)"/>. A copy running as administrator can
    /// be asked only by a copy that is too.
    /// </summary>
    public static QuitRequest AskToQuit(string quitEventName)
    {
        EventWaitHandle? quit = null;
        try
        {
            if (!EventWaitHandle.TryOpenExisting(quitEventName, out quit)) return QuitRequest.NoneRunning;
            quit.Set();
            return QuitRequest.Asked;
        }
        catch (UnauthorizedAccessException)
        {
            return QuitRequest.NeedsAdministrator;
        }
        finally
        {
            quit?.Dispose();
        }
    }

    private static T? TryOpen<T>(Func<T> open) where T : class
    {
        try
        {
            return open();
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool Acquire(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // The copy before ended without letting go (it crashed); the mutex is this one's now.
            return true;
        }
    }

    /// <summary>
    /// Run <paramref name="openList"/> on <paramref name="context"/> each time the app is launched
    /// again, until the returned registration is disposed. Dispose it before the context's UI goes:
    /// disposal waits for a signal being handled, so none is posted to a torn-down context.
    /// </summary>
    public IDisposable OnSecondLaunch(SynchronizationContext context, Action openList) => Listen(_openList, context, openList);

    /// <summary>
    /// Run <paramref name="quit"/> on <paramref name="context"/> when another copy asks this one to
    /// quit (<see cref="AskToQuit"/>), until the returned registration is disposed. As with
    /// <see cref="OnSecondLaunch"/>, dispose it before the context's UI goes.
    /// </summary>
    public IDisposable OnQuitRequest(SynchronizationContext context, Action quit) => Listen(_quit, context, quit);

    private static Listening Listen(EventWaitHandle signal, SynchronizationContext context, Action handle)
    {
        var wait = ThreadPool.RegisterWaitForSingleObject(signal,
            (_, _) => context.Post(_ => handle(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        return new Listening(wait);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _openList.Dispose();
        _quit.Dispose();
        // Let go before closing, so a copy taking over gets it at once rather than as abandoned.
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    private sealed class Listening(RegisteredWaitHandle wait) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // Unregister signals once no callback is running; the callback only posts, so this is short.
            using var done = new ManualResetEvent(false);
            if (wait.Unregister(done)) done.WaitOne();
        }
    }

    private const uint ASFW_ANY = unchecked((uint)-1);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
