using GameBackdrop.Core.Startup;

namespace GameBackdrop.Core.Tests;

/// <summary>Task Scheduler with room for one task: the app's.</summary>
internal sealed class FakeScheduledTask(string exePath) : IScheduledTask
{
    public ScheduledTaskInfo? Task { get; set; }
    public int Registers { get; private set; }
    public int Runs { get; private set; }
    public bool FailRun { get; set; }

    /// <summary>A task left by a copy of the app somewhere else.</summary>
    public void RegisteredBy(string otherExe, bool atLogon = false) => Task = new(otherExe, atLogon);

    public ScheduledTaskInfo? Read() => Task;

    public void Register(bool atLogon)
    {
        Registers++;
        Task = new(exePath, atLogon);
    }

    public void Run()
    {
        if (FailRun) throw new UnauthorizedAccessException("The task can't be run.");
        Runs++;
    }

    public void Delete() => Task = null;
}
