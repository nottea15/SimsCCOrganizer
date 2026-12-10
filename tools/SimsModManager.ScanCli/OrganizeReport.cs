using SimsModManager.Core.Creators;
using SimsModManager.Core.Game;
using SimsModManager.Core.Organizing;
using SimsModManager.Core.Scanning;

namespace SimsModManager.ScanCli;

/// <summary>
/// A dry run of organize: scans, detects creators (confident ones only, as the wizard uses them), plans with a
/// template and prints what would move and whether the plan keeps the rules. Executes nothing.
/// </summary>
internal static class OrganizeReport
{
    public static async Task<int> PrintAsync(TextWriter output, GamePaths paths, string? pattern, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        FolderTemplate? template = FolderTemplate.CategoryCreator;
        if (pattern is not null && !FolderTemplate.TryParse(pattern, out template, out var error))
        {
            Console.Error.WriteLine($"Template \"{pattern}\": {error}");
            return 1;
        }

        var scan = await ModScanner.ScanAsync(paths, progress: progress, ct: ct);
        var files = scan.Files.Where(f => !f.Disabled).ToList();
        var creators = CreatorDetector.Detect([.. files.Select(f => new CreatorInput(f.RelativePath, f.Zone))]);
        var items = files
            .Select((f, i) => new OrganizeItem(f.RelativePath, f.Kind, f.Classification, f.Problems, creators[i] is { IsConfident: true } c ? c.Name : null))
            .ToList();

        var options = new OrganizeOptions(template, scan.MaxPackageDepth >= 0 ? scan.MaxPackageDepth : ResourceCfg.DefaultMaxPackageDepth);
        var plan = OrganizePlanner.Plan(paths, items, options);
        if (progress is ConsoleProgress console)
        {
            console.Clear();
        }

        var steps = plan.Operation.Steps;
        await output.WriteLineAsync($"Template: {template.DisplayName} ({template.Pattern}), packages up to {options.MaxPackageDepth} folders deep");
        await output.WriteLineAsync($"{items.Count:N0} files: {plan.Moves.Count:N0} move, {items.Count - plan.Moves.Count:N0} stay, {plan.RenamedCount:N0} renamed");
        await output.WriteLineAsync($"Steps: {steps.Count(s => s.Action == Core.Operations.StepAction.CreateDirectory):N0} new folders, "
            + $"{steps.Count(s => s.Action == Core.Operations.StepAction.DeleteDirectoryIfEmpty):N0} emptied folders tidied");
        foreach (var group in plan.Moves.GroupBy(m => m.Reason).OrderBy(g => g.Key))
        {
            await output.WriteLineAsync($"  {group.Key}: {group.Count():N0}");
        }

        await output.WriteLineAsync(plan.IsExecutable ? "Rules: all kept" : $"Rules: {plan.Violations.Count} VIOLATIONS (not executable)");
        foreach (var violation in plan.Violations.Take(20))
        {
            await output.WriteLineAsync($"  {violation.Rule}: {violation.Message}");
        }

        await output.WriteLineAsync("\nTop folders after organizing:");
        foreach (var folder in plan.Moves.GroupBy(m => Path.GetDirectoryName(m.To) ?? "").OrderByDescending(g => g.Count()).Take(25))
        {
            await output.WriteLineAsync($"  {folder.Count(),5}  {folder.Key}");
        }

        await output.WriteLineAsync("\nRenamed (first 15):");
        foreach (var move in plan.Moves.Where(m => m.Renamed).Take(15))
        {
            await output.WriteLineAsync($"  {move.From}\n    → {move.To}");
        }

        return plan.IsExecutable ? 0 : 3;
    }
}
