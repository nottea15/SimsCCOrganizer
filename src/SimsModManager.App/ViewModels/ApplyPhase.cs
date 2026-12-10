namespace SimsModManager.App.ViewModels;

/// <summary>Where the Organize wizard's Apply step is.</summary>
public enum ApplyPhase
{
    /// <summary>Not started.</summary>
    Ready,

    /// <summary>Started: checking that the game is closed. Already counts as running, so the wizard can't close.</summary>
    Starting,

    /// <summary>Zipping Mods first; can be cancelled, and then nothing has changed.</summary>
    BackingUp,

    /// <summary>The journal batch is running; it can't be cancelled half-way (Undo reverses it afterwards).</summary>
    Moving,

    /// <summary>Every file is in place.</summary>
    Done,

    /// <summary>Nothing moved: the game was running, a pre-flight check refused, the backup failed or was cancelled.</summary>
    NotStarted,

    /// <summary>The batch stopped part-way; the shell's banner offers Retry or Roll back.</summary>
    Stopped,
}
