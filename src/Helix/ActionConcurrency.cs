namespace Helix;

/// <summary>What an asynchronous action does when it is invoked again while an earlier invocation runs.</summary>
public enum ActionConcurrency
{
    /// <summary>Runs it after the earlier invocations (the default).</summary>
    Queue,
    /// <summary>Acknowledges it without running or rendering it, as a second click on a busy button.</summary>
    IgnoreWhileRunning,
}
