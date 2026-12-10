namespace SimsModManager.App.ViewModels;

/// <summary>A line on a problem card: a file, and where "Fix all" would put it (empty when it stays).</summary>
public sealed record ProblemExample(string From, string To)
{
    public bool HasTo => To.Length > 0;
    /// <summary>" → SCRIPTS\" after the file name; empty when the file stays (a Run can't be hidden).</summary>
    public string ToText => HasTo ? " → " + To : "";
}
