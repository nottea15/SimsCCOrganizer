namespace SimsModManager.App.ViewModels;

/// <summary>
/// One row of the merge dialog's checklist (design/phase8.html 08c): an icon (✓ fine, − left out, ! needs a
/// decision), a sentence starting with a bold part, a grey note on the right, and the files it's about.
/// </summary>
public sealed record MergeCheckLine(MergeCheckIcon Icon, string Bold, string Rest, string Right = "", string Sub = "")
{
    public bool IsOk => Icon == MergeCheckIcon.Ok;
    public bool IsOut => Icon == MergeCheckIcon.Out;
    public bool IsWarn => Icon == MergeCheckIcon.Warn;
    public string Glyph => Icon switch { MergeCheckIcon.Ok => "✓", MergeCheckIcon.Out => "−", _ => "!" };
    public bool HasSub => Sub.Length > 0;
}
