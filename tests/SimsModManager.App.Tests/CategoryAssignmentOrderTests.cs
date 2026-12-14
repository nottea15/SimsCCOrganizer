using SimsModManager.App.Tests.Headless;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;

namespace SimsModManager.App.Tests;

/// <summary>
/// "Move to category…" clicked again before the last one finished: the last choice wins, in the database and in the
/// library. On the UI thread, as in the app: off it, the shell's reloads would run in parallel, which the app never does.
/// </summary>
[Collection("Avalonia")]
public sealed class CategoryAssignmentOrderTests(AvaloniaSession avalonia)
{
    [Fact]
    public Task TwoAssignments_InARow_TheLibraryShowsTheLastOne() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        var shell = await CategoriesTests.StartAsync(harness);
        var sofa = Sofa(shell);

        // The second starts while the first one's reload is still reading.
        var first = shell.AssignCategoryAsync(new CategoryAssignRequest([sofa], new(Category.Tuning)));
        var second = shell.AssignCategoryAsync(new CategoryAssignRequest([sofa], new(Category.PoseAnimation)));
        await Task.WhenAll(first, second);

        await AssertShowsAsync(harness, shell, sofa, new(Category.PoseAnimation));
    });

    [Fact]
    public Task ManyAssignments_InARow_TheLastOneIsSaved() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        var shell = await CategoriesTests.StartAsync(harness);
        var sofa = Sofa(shell);
        Category[] order = [Category.Tuning, Category.BuildBuy, Category.ScriptMod, Category.CreateASim];

        // Quick clicks, each before the earlier ones saved. Each save reads what's there before it writes, so
        // without running them one at a time a later click's write could land first and an earlier choice would win.
        var clicks = new List<Task>();
        for (var i = 0; i < 12; i++)
        {
            clicks.Add(shell.AssignCategoryAsync(new CategoryAssignRequest([sofa], new(order[i % order.Length]))));
        }

        clicks.Add(shell.AssignCategoryAsync(new CategoryAssignRequest([sofa], new(Category.PoseAnimation))));
        await Task.WhenAll(clicks);

        await AssertShowsAsync(harness, shell, sofa, new(Category.PoseAnimation));
    });

    private static long Sofa(MainWindowViewModel shell) =>
        CategoriesTests.Cards(shell).Single(c => c.Item.FileName == "sofa.package").Item.Id;

    private static async Task AssertShowsAsync(ShellHarness harness, MainWindowViewModel shell, long file, CategoryKey expected)
    {
        Assert.Null(shell.Problem);
        var library = Assert.IsType<Core.Data.LibraryInfo>(shell.CurrentLibrary);
        Assert.Equal(expected, Assert.Single(await harness.Categories.AssignmentsAsync(library.Id)).Value);
        Assert.Equal(expected, CategoriesTests.Cards(shell).Single(c => c.Item.Id == file).Item.AssignedKey);
    }
}
