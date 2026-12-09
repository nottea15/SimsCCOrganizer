using SimsModManager.Core.Files;
using SimsModManager.Core.Packages;

namespace SimsModManager.Core.Classification;

/// <summary>
/// Decides a file's category from its kind and (for packages) its contents. A pure function: no IO,
/// no state, so it's trivially unit-testable (keep it that way, see the sims4-packages skill).
/// </summary>
public static class Classifier
{
    public static FileClassification Classify(FileKind kind, PackageSummary? package) => kind switch
    {
        FileKind.Package => package is null ? FileClassification.Corrupt : ClassifyPackage(package),
        FileKind.Script => FileClassification.Of(Category.ScriptMod),
        FileKind.TrayItem => FileClassification.Of(Category.TrayItem),
        FileKind.Archive => FileClassification.Of(Category.Archive),
        FileKind.Config => FileClassification.Of(Category.Config),
        FileKind.Junk => FileClassification.Of(Category.Junk),
        _ => FileClassification.Unknown,
    };

    private static FileClassification ClassifyPackage(PackageSummary p)
    {
        if (p.ResourceCount == 0)
        {
            return new FileClassification(Category.Unknown, null, ClassificationHints.Empty);
        }

        var hasCas = p.CasPartCount > 0;
        var hasObjects = p.ObjectCount > 0;
        var hasTuning = p.TuningCount > 0;
        var hasClips = p.ClipCount > 0;

        // Objects normally ship with their own object tuning, so objects + tuning is NOT "mixed".
        // CAS parts never need tuning, so CAS + tuning (or CAS + objects) is.
        var mixed = (hasCas && hasObjects) || (hasCas && hasTuning);
        var hints = mixed ? ClassificationHints.Mixed : ClassificationHints.None;

        if (hasCas && p.CasPartCount >= p.ObjectCount)
        {
            var sub = p.DominantBodyType is { } bodyType ? BodyTypes.ToSubcategory(bodyType) : CasSubcategory.Other;
            return new FileClassification(Category.CreateASim, sub, hints);
        }

        if (hasObjects)
        {
            return new FileClassification(Category.BuildBuy, null, hints);
        }

        if (hasClips)
        {
            return new FileClassification(Category.PoseAnimation, null, hasTuning ? ClassificationHints.Mixed : hints);
        }

        if (hasTuning)
        {
            return new FileClassification(Category.Tuning, null, hints);
        }

        return new FileClassification(Category.Unknown, null, hints);
    }
}
