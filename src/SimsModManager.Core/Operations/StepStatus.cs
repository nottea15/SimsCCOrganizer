namespace SimsModManager.Core.Operations;

/// <summary>Where one step is. Stored by name in <c>operation_steps.status</c>.</summary>
public enum StepStatus
{
    /// <summary>Not executed yet.</summary>
    Planned,

    /// <summary>Its change is on disk (made by this batch). A roll back or undo reverses it.</summary>
    Done,

    /// <summary>It had nothing to do (the directory already existed, or wasn't empty). Nothing to reverse.</summary>
    Skipped,

    /// <summary>It threw; <c>Error</c> says why. The batch stopped here.</summary>
    Failed,

    /// <summary>It was Done, and a roll back reversed it.</summary>
    RolledBack,
}
