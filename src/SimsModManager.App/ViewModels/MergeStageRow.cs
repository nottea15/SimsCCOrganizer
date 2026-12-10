namespace SimsModManager.App.ViewModels;

/// <summary>A line of the merge progress list: done (✓, green), now (●, bold) or still to do (○, faint).</summary>
public sealed record MergeStageRow(string Text, bool IsDone, bool IsNow)
{
    public bool IsTodo => !IsDone && !IsNow;
    public string Glyph => IsDone ? "✓" : IsNow ? "●" : "○";
}
