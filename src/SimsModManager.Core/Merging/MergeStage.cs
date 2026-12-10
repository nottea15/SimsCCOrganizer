namespace SimsModManager.Core.Merging;

/// <summary>The merge dialog's progress steps (design/phase8.html 08c), in order.</summary>
public enum MergeStage
{
    Checking,
    ZippingOriginals,
    WritingPackage,
    MovingFiles,
    Done,
}
