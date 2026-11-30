using System.ComponentModel;
using System.Runtime.InteropServices;
using GameBackdrop.Core.Startup;

namespace GameBackdrop.Windows.Tests;

/// <summary>
/// The single-instance guard against real named mutexes. A mutex belongs to the thread that took
/// it, so each "other copy" here runs on a thread of its own, as a second process would.
/// </summary>
public sealed class SingleInstanceTests
{
    private readonly string _name = $@"Local\GameBackdrop.Tests.{Guid.NewGuid():N}";
    private string EventName => _name + ".OpenList";
    private string QuitName => _name + ".Quit";

    [Fact]
    public void ASecondLaunchAsksTheRunningCopyToOpenItsList()
    {
        using var running = SingleInstance.Claim(_name, EventName, TimeSpan.Zero);
        Assert.NotNull(running);
        using var opened = new ManualResetEventSlim();
        using var listening = running.OnSecondLaunch(new SynchronizationContext(), opened.Set);

        Assert.Null(OnOwnThread(() => SingleInstance.Claim(_name, EventName, TimeSpan.Zero)));

        Assert.True(opened.Wait(TimeSpan.FromSeconds(5)), "the running copy wasn't asked to open its list");
    }

    [Fact]
    public void ATakeoverThatGivesUpDoesNotAskTheRunningCopyToOpenItsList()
    {
        using var running = SingleInstance.Claim(_name, EventName, TimeSpan.Zero);
        Assert.NotNull(running);
        using var opened = new ManualResetEventSlim();
        using var listening = running.OnSecondLaunch(new SynchronizationContext(), opened.Set);

        Assert.Null(OnOwnThread(() => SingleInstance.Claim(_name, EventName, TimeSpan.FromMilliseconds(200))));

        Assert.False(opened.Wait(TimeSpan.FromMilliseconds(500)), "a takeover opened the running copy's list");
    }

    [Fact]
    public void AnOpenListEventThisUserMayNotOpenCountsAsARunningCopy()
    {
        // An administrator copy's event, as its mutex in the test below.
        var handle = CreateLockedEvent(EventName);
        try
        {
            Assert.Null(SingleInstance.Claim(_name, EventName, TimeSpan.Zero));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [Fact]
    public void AQuitEventThisUserMayNotOpenCountsAsARunningCopyAndLeavesNoOpenListEventBehind()
    {
        var handle = CreateLockedEvent(QuitName);
        try
        {
            Assert.Null(SingleInstance.Claim(_name, EventName, TimeSpan.Zero));
            Assert.False(EventExists(EventName), "the open-list event made for the claim was left open");
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    [Fact]
    public void AGuardThisUserMayNotOpenLeavesNoEventBehind()
    {
        var handle = CreateLockedMutex(_name);
        try
        {
            Assert.Null(SingleInstance.Claim(_name, EventName, TimeSpan.Zero));
            Assert.False(EventExists(EventName), "the open-list event made for the claim was left open");
            Assert.False(EventExists(QuitName), "the quit event made for the claim was left open");
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private static bool EventExists(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var opened)) return false;
        opened.Dispose();
        return true;
    }

    [Fact]
    public void TheFirstCopyGetsTheGuardAndASecondDoesNot()
    {
        using var first = SingleInstance.Claim(_name, EventName, TimeSpan.Zero);

        Assert.NotNull(first);
        Assert.Null(OnOwnThread(() => SingleInstance.Claim(_name, EventName, TimeSpan.Zero)));
    }

    [Fact]
    public void ACopyStartedAfterTheFirstOneQuitGetsTheGuard()
    {
        var first = SingleInstance.Claim(_name, EventName, TimeSpan.Zero);
        Assert.NotNull(first);
        first.Dispose();

        using var next = SingleInstance.Claim(_name, EventName, TimeSpan.Zero);

        Assert.NotNull(next);
    }

    [Fact]
    public async Task ACopyTakingOverWaitsUntilTheRunningCopyHasQuit()
    {
        using var running = new HeldElsewhere(_name);

        var takeover = Task.Run(() =>
        {
            using var guard = SingleInstance.Claim(_name, EventName, TimeSpan.FromSeconds(10));
            return guard is not null;
        });
        await Task.Delay(300);
        Assert.False(takeover.IsCompleted, "the takeover went ahead while the other copy still ran");
        running.Release();

        Assert.True(await takeover.ConfigureAwait(true));
    }

    [Fact]
    public void ACopyTakingOverGivesUpWhenTheRunningCopyDoesNotQuitInTime()
    {
        using var running = new HeldElsewhere(_name);

        Assert.Null(OnOwnThread(() => SingleInstance.Claim(_name, EventName, TimeSpan.FromMilliseconds(200))));
    }

    [Fact]
    public void ACopyThatEndedWithoutLettingGoDoesNotBlockTheNextOne()
    {
        // A thread that ends holding a mutex abandons it, as a copy that crashes does.
        var holder = new Thread(() => SingleInstance.Claim(_name, EventName, TimeSpan.Zero));
        holder.Start();
        holder.Join();

        using var next = SingleInstance.Claim(_name, EventName, TimeSpan.FromSeconds(5));

        Assert.NotNull(next);
    }

    [Fact]
    public void AGuardThisUserMayNotOpenCountsAsARunningCopy()
    {
        // A copy running as administrator makes the mutex with an administrators-only DACL, which
        // a normal copy can't open. Here a DACL denying everyone stands in for it.
        var handle = CreateLockedMutex(_name);
        try
        {
            Assert.Null(SingleInstance.Claim(_name, EventName, TimeSpan.Zero));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [Fact]
    public void AnUninstallAsksTheRunningCopyToQuitAndThenTakesItsPlace()
    {
        using var quitAsked = new ManualResetEventSlim();
        using var running = new HeldElsewhere(_name, onQuit: quitAsked.Set);

        Assert.Equal(QuitRequest.Asked, SingleInstance.AskToQuit(QuitName));
        Assert.True(quitAsked.Wait(TimeSpan.FromSeconds(5)), "the running copy wasn't asked to quit");

        running.Release();
        using var gone = new RunningCopy(TimeSpan.FromSeconds(5), QuitName, _name, EventName).TryHold();
        Assert.NotNull(gone);
    }

    [Fact]
    public void WithNoCopyRunningThereIsNoneToAsk()
    {
        Assert.Equal(QuitRequest.NoneRunning, SingleInstance.AskToQuit(QuitName));
        using var gone = new RunningCopy(TimeSpan.Zero, QuitName, _name, EventName).TryHold();
        Assert.NotNull(gone);
    }

    [Fact]
    public void AQuitEventThisUserMayNotOpenNeedsAdministrator()
    {
        var locked = CreateLockedEvent(QuitName);
        try
        {
            Assert.Equal(QuitRequest.NeedsAdministrator, SingleInstance.AskToQuit(QuitName));
        }
        finally
        {
            CloseHandle(locked);
        }
    }

    [Fact]
    public void ASecondLaunchDoesNotAskTheRunningCopyToQuit()
    {
        using var running = SingleInstance.Claim(_name, EventName, TimeSpan.Zero);
        Assert.NotNull(running);
        using var quitAsked = new ManualResetEventSlim();
        using var listening = running.OnQuitRequest(new SynchronizationContext(), quitAsked.Set);

        Assert.Null(OnOwnThread(() => SingleInstance.Claim(_name, EventName, TimeSpan.Zero)));

        Assert.False(quitAsked.Wait(TimeSpan.FromMilliseconds(500)), "a second launch asked the running copy to quit");
    }

    [Fact]
    public void EachSettingsScopeHasItsOwnQuitSignal()
    {
        var real = SingleInstance.QuitEventNameFor(null);
        var test = SingleInstance.QuitEventNameFor(@"C:\Temp\a\settings.json");

        Assert.NotEqual(real, test);
        Assert.Equal(test, SingleInstance.QuitEventNameFor(@"c:\temp\A\SETTINGS.json"));
        Assert.NotEqual(test, SingleInstance.QuitEventNameFor(@"C:\Temp\b\settings.json"));
    }

    [Fact]
    public void TheRealCopyKeepsItsNames()
    {
        Assert.Equal(@"Local\GameBackdrop.SingleInstance", SingleInstance.MutexNameFor(null));
        Assert.Equal(@"Local\GameBackdrop.OpenList", SingleInstance.OpenListEventNameFor(null));
        Assert.Equal(@"Local\GameBackdrop.Quit", SingleInstance.QuitEventNameFor(null));
    }

    [Fact]
    public void EachSettingsScopeHasItsOwnMutexAndOpenListSignal()
    {
        const string a = @"C:\Temp\a\settings.json", b = @"C:\Temp\b\settings.json";

        Assert.NotEqual(SingleInstance.MutexNameFor(null), SingleInstance.MutexNameFor(a));
        Assert.Equal(SingleInstance.MutexNameFor(a), SingleInstance.MutexNameFor(@"c:\temp\A\SETTINGS.json"));
        Assert.NotEqual(SingleInstance.MutexNameFor(a), SingleInstance.MutexNameFor(b));

        Assert.NotEqual(SingleInstance.OpenListEventNameFor(null), SingleInstance.OpenListEventNameFor(a));
        Assert.Equal(SingleInstance.OpenListEventNameFor(a), SingleInstance.OpenListEventNameFor(@"c:\temp\A\SETTINGS.json"));
        Assert.NotEqual(SingleInstance.OpenListEventNameFor(a), SingleInstance.OpenListEventNameFor(b));
    }

    [Fact]
    public void TwoTestCopiesWithDifferentSettingsFilesRunSideBySideAndOpenNothing()
    {
        using var running = Held(SingleInstance.Claim(TimeSpan.Zero, ScratchSettings()));
        using var opened = new ManualResetEventSlim();
        using var listening = running.OnSecondLaunch(new SynchronizationContext(), opened.Set);

        Assert.True(OnOwnThread(() => Claimed(SingleInstance.Claim(TimeSpan.Zero, ScratchSettings()))), "a test copy of another settings file didn't run");
        Assert.False(opened.Wait(TimeSpan.FromMilliseconds(500)), "a test copy of another settings file opened the running copy's list");
    }

    [Fact]
    public void ASecondTestCopyWithTheSameSettingsFileOpensTheRunningOnesList()
    {
        var settings = ScratchSettings();
        using var running = Held(SingleInstance.Claim(TimeSpan.Zero, settings));
        using var opened = new ManualResetEventSlim();
        using var listening = running.OnSecondLaunch(new SynchronizationContext(), opened.Set);

        Assert.False(OnOwnThread(() => Claimed(SingleInstance.Claim(TimeSpan.Zero, settings))), "a second test copy of the same settings file ran");
        Assert.True(opened.Wait(TimeSpan.FromSeconds(5)), "the running test copy wasn't asked to open its list");
    }

    [Fact]
    public void ATestCopyHoldsItsOwnNameAndLeavesTheRealOneFree()
    {
        var settings = ScratchSettings();
        using var testCopy = Held(SingleInstance.Claim(TimeSpan.Zero, settings));

        Assert.False(OnOwnThread(() => Claimed(SingleInstance.Claim(TimeSpan.Zero, settings))), "another thread took the test copy's name");
        Assert.True(OnOwnThread(RealMutexIsFree), "the test copy holds the real copy's mutex");
    }

    [Fact]
    public void UninstallingATestCopyQuitsOnlyThatCopy()
    {
        var mine = ScratchSettings();
        using var mineAsked = new ManualResetEventSlim();
        using var otherAsked = new ManualResetEventSlim();
        using var running = Held(SingleInstance.Claim(TimeSpan.Zero, mine));
        using var mineListening = running.OnQuitRequest(new SynchronizationContext(), mineAsked.Set);
        using var other = Held(SingleInstance.Claim(TimeSpan.Zero, ScratchSettings()));
        using var otherListening = other.OnQuitRequest(new SynchronizationContext(), otherAsked.Set);
        var uninstall = RunningCopy.For(TimeSpan.Zero, mine);

        Assert.Equal(QuitRequest.Asked, uninstall.AskToQuit());

        Assert.True(mineAsked.Wait(TimeSpan.FromSeconds(5)), "the test copy wasn't asked to quit");
        Assert.False(otherAsked.Wait(TimeSpan.FromMilliseconds(500)), "a test copy of another settings file was asked to quit");
        // Its uninstall waits for its own copy only: held while that runs, free once it lets go.
        Assert.False(OnOwnThread(() => Claimed(uninstall.TryHold())), "the uninstall didn't wait for its own copy");
        running.Dispose();
        Assert.True(OnOwnThread(() => Claimed(uninstall.TryHold())), "the uninstall waited for another copy");
    }

    /// <summary>
    /// Whether another thread can take the real copy's mutex (letting go at once). Held by
    /// someone else only when the real app runs on this PC, so then it counts as free if it does.
    /// </summary>
    private static bool RealMutexIsFree()
    {
        if (!Mutex.TryOpenExisting(SingleInstance.MutexName, out var mutex)) return true;
        using (mutex)
        {
            bool taken;
            try
            {
                taken = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                taken = true;
            }
            if (taken)
            {
                mutex.ReleaseMutex();
                return true;
            }
            return System.Diagnostics.Process.GetProcessesByName("GameBackdrop").Length > 0;
        }
    }

    private static SingleInstance Held(SingleInstance? guard) => guard ?? throw new InvalidOperationException("Not acquired.");

    /// <summary>Whether the guard was had, let go on the thread that took it.</summary>
    private static bool Claimed(IDisposable? guard)
    {
        using (guard) return guard is not null;
    }

    private static string ScratchSettings() => Path.Combine(Path.GetTempPath(), $"GameBackdrop.Tests.{Guid.NewGuid():N}", "settings.json");

    [Fact]
    public void ACopyOfAnotherScopeIsNotAskedToQuit()
    {
        using var quitAsked = new ManualResetEventSlim();
        using var running = new HeldElsewhere(_name, onQuit: quitAsked.Set);

        Assert.Equal(QuitRequest.NoneRunning, SingleInstance.AskToQuit(_name + ".Quit.test-0000"));

        Assert.False(quitAsked.Wait(TimeSpan.FromMilliseconds(500)), "a copy of another scope was asked to quit");
    }

    private static T? OnOwnThread<T>(Func<T> work)
    {
        T? result = default;
        var thread = new Thread(() => result = work());
        thread.Start();
        thread.Join();
        return result;
    }

    /// <summary>The guard held by another copy (another thread) until <see cref="Release"/>.</summary>
    private sealed class HeldElsewhere : IDisposable
    {
        private readonly ManualResetEventSlim _acquired = new(), _release = new();
        private readonly Thread _thread;

        public HeldElsewhere(string name, Action? onQuit = null)
        {
            _thread = new Thread(() =>
            {
                using var guard = SingleInstance.Claim(name, name + ".OpenList", TimeSpan.Zero) ?? throw new InvalidOperationException("Not acquired.");
                using var listening = onQuit is null ? null : guard.OnQuitRequest(new SynchronizationContext(), onQuit);
                _acquired.Set();
                _release.Wait();
            });
            _thread.Start();
            _acquired.Wait();
        }

        public void Release() => _release.Set();

        public void Dispose()
        {
            _release.Set();
            _thread.Join();
            _acquired.Dispose();
            _release.Dispose();
        }
    }

    private static nint CreateLockedMutex(string name) => WithLockedDescriptor(a => CreateMutex(ref a, false, name));

    private static nint CreateLockedEvent(string name) => WithLockedDescriptor(a => CreateEvent(ref a, false, false, name));

    /// <summary>Create a named object with a DACL that denies everyone, standing in for an administrator copy's.</summary>
    private static nint WithLockedDescriptor(Func<SECURITY_ATTRIBUTES, nint> create)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor("D:(D;;GA;;;WD)", 1, out var descriptor, out _))
            throw new Win32Exception();
        try
        {
            var attributes = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = descriptor };
            var handle = create(attributes);
            return handle != 0 ? handle : throw new Win32Exception();
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES { public int nLength; public nint lpSecurityDescriptor; public int bInheritHandle; }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW")]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out nint descriptor, out uint size);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateMutexW")]
    private static extern nint CreateMutex(ref SECURITY_ATTRIBUTES attributes, bool initialOwner, string name);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateEventW")]
    private static extern nint CreateEvent(ref SECURITY_ATTRIBUTES attributes, bool manualReset, bool initialState, string name);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
