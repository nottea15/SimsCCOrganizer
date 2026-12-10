using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Views;

/// <summary>Small converters for the Organize wizard (purely visual).</summary>
public static class WizardConverters
{
    /// <summary>The line before a step: every step but the first has one.</summary>
    public static FuncValueConverter<int, bool> NotFirst { get; } = new(n => n > 1);

    /// <summary>A preview tree row's indent: 18 px a level after 12 px (mockup .tn padding-left 12/30/48…).</summary>
    public static FuncValueConverter<int, Thickness> Indent { get; } = new(depth => new Thickness(12 + (depth * 18), 0, 12, 0));

    /// <summary>A tree row's icon outline (24×24 paths, drawn as strokes like the rest of the app's icons).</summary>
    public static FuncValueConverter<TreeIcon, Geometry?> Icon { get; } = new(icon => icon switch
    {
        TreeIcon.Folder => FolderIcon,
        TreeIcon.Script => ScriptIcon,
        TreeIcon.Tray => TrayIcon,
        _ => FileIcon,
    });

    private static readonly Geometry FolderIcon = Geometry.Parse("M3 7h7l2 2h9v10H3V7Z");
    private static readonly Geometry FileIcon = Geometry.Parse("M6 3h8l4 4v14H6V3Zm8 0v4h4");
    private static readonly Geometry ScriptIcon = Geometry.Parse("M9 8 5 12l4 4M15 8l4 4-4 4");
    private static readonly Geometry TrayIcon = Geometry.Parse("M4 11 12 4l8 7v9H4v-9Zm6 9v-5h4v5");
}
