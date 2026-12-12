using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The picture a card shows when its file has no thumbnail (design/ui-mockup.html's emoji thumbs): what the file is,
/// by what the app detected, not the category the user put it in (a hair in "Holiday" is still hair).
/// </summary>
public static class ItemIcons
{
    public static string Of(FileKind kind, CategoryKey detected, FileProblems problems = FileProblems.None)
    {
        if ((problems & (FileProblems.Corrupt | FileProblems.Unreadable | FileProblems.EmptyFile)) != 0)
        {
            return "⚠️";
        }

        return kind switch
        {
            FileKind.Script => "🧩",
            FileKind.TrayItem => "🏠",
            FileKind.Archive => "🗜️",
            FileKind.Config => "⚙️",
            FileKind.Junk => "📄",
            _ => detected.Category switch
            {
                Category.CreateASim => Of(detected.Subcategory ?? CasSubcategory.Other),
                Category.BuildBuy => "🛋️",
                Category.ScriptMod => "🧩",
                Category.Tuning => "⚙️",
                Category.PoseAnimation => "🤸",
                Category.TrayItem => "🏠",
                Category.Corrupt => "⚠️",
                _ => "📦",
            },
        };
    }

    private static string Of(CasSubcategory sub) => sub switch
    {
        CasSubcategory.Hair => "💇",
        CasSubcategory.Hat => "👒",
        CasSubcategory.Top => "👚",
        CasSubcategory.Bottom => "👖",
        CasSubcategory.FullBody => "👗",
        CasSubcategory.Shoes => "👟",
        CasSubcategory.Accessory => "💍",
        CasSubcategory.FacialHair => "🧔",
        CasSubcategory.Makeup => "💄",
        CasSubcategory.Eyebrows => "🤨",
        CasSubcategory.Eyes => "👁️",
        CasSubcategory.SkinDetail => "✨",
        CasSubcategory.Tattoo => "🐉",
        _ => "👤",
    };
}
