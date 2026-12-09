namespace SimsModManager.App.ViewModels;

/// <summary>What the top-bar pill knows about the game.</summary>
public enum GameState
{
    /// <summary>The first check hasn't finished yet.</summary>
    Checking,
    NotRunning,
    Running,

    /// <summary>The last check failed; treated like "running" in the UI, never as safe.</summary>
    Unknown,
}
