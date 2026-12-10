namespace SimsModManager.Core.Merging;

public static class MergeLimits
{
    /// <summary>
    /// The largest merged file we make (500 MB). Bigger packages load fine, but the merge holds the resources in
    /// memory while it writes, a damaged giant file takes far more CC with it, and unmerging one is slow.
    /// </summary>
    public const long MaxBytes = 500L * 1024 * 1024;
}
