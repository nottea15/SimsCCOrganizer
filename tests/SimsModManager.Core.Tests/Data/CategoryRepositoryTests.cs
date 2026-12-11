using SimsModManager.Core.Categories;
using SimsModManager.Core.Classification;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;
using SimsModManager.Core.Scanning;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Data;

public sealed class CategoryRepositoryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CategoryKey Cas = new(Category.CreateASim);
    private static readonly CategoryKey Hair = new(Category.CreateASim, CasSubcategory.Hair);
    private readonly TempDirectory _temp = new();
    private readonly Database _db;
    private readonly CategoryRepository _categories;

    public CategoryRepositoryTests()
    {
        _db = new Database(_temp.Combine("index.db"));
        _categories = new CategoryRepository(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Names_AreSaved_PerLibrary_AndReadBack()
    {
        var library = await LibraryAsync("The Sims 4");
        var other = await LibraryAsync("Other Sims 4");
        Assert.True((await _categories.GetAsync(library)).IsEmpty);

        await _categories.SaveAsync(library, new CategoryCatalog([new(Cas, "CAS", "C"), new(Hair, "Hairstyles")]), Now);

        var catalog = await _categories.GetAsync(library);
        Assert.Equal([new CategoryEntry(Cas, "CAS", "C"), new CategoryEntry(Hair, "Hairstyles")], catalog.Names);
        Assert.True((await _categories.GetAsync(other)).IsEmpty);
    }

    [Fact]
    public async Task Saving_ReplacesTheNames_AndAResetLeavesNoRowBehind()
    {
        var library = await LibraryAsync("The Sims 4");
        await _categories.SaveAsync(library, new CategoryCatalog([new(Cas, "CAS"), new(Hair, "Hairstyles")]), Now);

        await _categories.SaveAsync(library, new CategoryCatalog([new(Hair, "Long hair")]), Now);

        Assert.Equal([new CategoryEntry(Hair, "Long hair")], (await _categories.GetAsync(library)).Names);
        await _categories.SaveAsync(library, CategoryCatalog.Default, Now);
        Assert.Equal(0, await _db.RunAsync(c => Dapper.SqlMapper.ExecuteScalarAsync<int>(c, "SELECT COUNT(*) FROM categories"), default));
    }

    [Fact]
    public async Task OwnFolders_AreSavedWithTheNames_AndResetToo()
    {
        var library = await LibraryAsync("The Sims 4");

        await _categories.SaveAsync(library, new CategoryCatalog([new(Cas, "CAS"), new(Hair, null, Folder: @"CC\Hair")]), Now);

        Assert.Equal([new CategoryEntry(Cas, "CAS"), new CategoryEntry(Hair, null, Folder: @"CC\Hair")], (await _categories.GetAsync(library)).Names);
        await _categories.SaveAsync(library, new CategoryCatalog([new(Cas, "CAS")]), Now);
        Assert.Null((await _categories.GetAsync(library)).OwnFolderOf(Hair));
    }

    [Fact]
    public async Task NamesWithProblems_AreRefused()
    {
        var library = await LibraryAsync("The Sims 4");

        await Assert.ThrowsAsync<ArgumentException>(() => _categories.SaveAsync(library, new CategoryCatalog([new(Cas, "Tray")]), Now));
        Assert.True((await _categories.GetAsync(library)).IsEmpty);
    }

    // ---- the user's own categories and assignments (Feature D) ----

    [Fact]
    public async Task OwnCategories_AreSaved_WithNewIds_AndSubcategoriesPointAtTheirCategory()
    {
        var library = await LibraryAsync("The Sims 4");
        var catalog = new CategoryCatalog(
        [
            new(CategoryKey.Custom(-1), "Holiday", Color: CategoryColors.Amber),
            new(CategoryKey.Custom(-2), "Christmas", Parent: CategoryKey.Custom(-1)),
            new(CategoryKey.Custom(-3), "Long hair", Parent: Cas, Folder: "CC Long"),
        ]);

        var saved = await _categories.SaveAsync(library, catalog, Now);

        var read = await _categories.GetAsync(library);
        Assert.Equal(saved.Names, read.Names);
        Assert.All(read.Customs, e => Assert.True(e.Key.CustomId > 0));
        var holiday = Assert.Single(read.Customs, e => e.Name == "Holiday").Key;
        Assert.Equal(holiday, Assert.Single(read.Customs, e => e.Name == "Christmas").Parent);
        Assert.Equal((Cas, "CC Long"), (read.ParentOf(Assert.Single(read.Customs, e => e.Name == "Long hair").Key), read.OwnFolderOf(read.Keys.Single(k => read.NameOf(k) == "Long hair"))));

        // Renamed and the subcategory deleted; the built-in row for Create-a-Sim stays while "Long hair" points at it.
        var changed = read.With(read.EntryOf(holiday) with { Name = "Holidays" }).Without(read.Customs.Single(e => e.Name == "Christmas").Key);
        await _categories.SaveAsync(library, changed, Now);
        var again = await _categories.GetAsync(library);
        Assert.Equal(["Long hair", "Holidays"], again.Customs.Select(e => e.Name));
        Assert.Equal(holiday, again.Customs.Single(e => e.Name == "Holidays").Key); // same row, same id
    }

    [Fact]
    public async Task Assignments_FollowTheFile_AndGoWhenTheirCategoryIsDeleted()
    {
        var library = await LibraryAsync("The Sims 4", "a.package", "b.package");
        var files = (await new FileRepository(_db).ListAsync(library)).Select(f => f.Id).Order().ToList();
        var saved = await _categories.SaveAsync(library, new CategoryCatalog([new(CategoryKey.Custom(-1), "Kitchen", Parent: new(Category.BuildBuy))]), Now);
        var kitchen = Assert.Single(saved.Customs).Key;

        Assert.Equal(2, await _categories.AssignAsync(library, files, kitchen, Now));
        Assert.Equal(1, await _categories.AssignAsync(library, [files[1]], Hair, Now)); // a built-in one: its row is made
        var assignments = await _categories.AssignmentsAsync(library);
        Assert.Equal([(files[0], kitchen), (files[1], Hair)], assignments.OrderBy(a => a.Key).Select(a => (a.Key, a.Value)));

        await _categories.SaveAsync(library, CategoryCatalog.Default, Now); // deletes Kitchen; Hair's row stays (assigned)
        Assert.Equal([(files[1], Hair)], (await _categories.AssignmentsAsync(library)).Select(a => (a.Key, a.Value)));
        Assert.Equal(1, await _categories.AssignAsync(library, [files[1]], null, Now)); // back to what was detected
        Assert.Empty(await _categories.AssignmentsAsync(library));
        Assert.Equal(0, await _db.RunAsync(c => Dapper.SqlMapper.ExecuteScalarAsync<int>(c, "SELECT COUNT(*) FROM categories"), default));
        await Assert.ThrowsAsync<ArgumentException>(() => _categories.AssignAsync(library, files, CategoryKey.Custom(999), Now));
    }

    [Fact]
    public async Task DeletingACategory_TakesItsSubcategoriesAndTheirFiles_Choices()
    {
        var library = await LibraryAsync("The Sims 4", "a.package");
        var file = Assert.Single(await new FileRepository(_db).ListAsync(library)).Id;
        var saved = await _categories.SaveAsync(library, new CategoryCatalog(
        [
            new(CategoryKey.Custom(-1), "Holiday"),
            new(CategoryKey.Custom(-2), "Christmas", Parent: CategoryKey.Custom(-1)),
        ]), Now);
        var christmas = saved.Customs.Single(e => e.Name == "Christmas");
        Assert.Equal(saved.Customs.Single(e => e.Name == "Holiday").Key, christmas.Parent);
        await _categories.AssignAsync(library, [file], christmas.Key, Now);

        await _categories.SaveAsync(library, saved.Without(saved.Customs.Single(e => e.Name == "Holiday").Key), Now);

        Assert.Empty((await _categories.GetAsync(library)).Customs);
        Assert.Empty(await _categories.AssignmentsAsync(library));
    }

    private async Task<long> LibraryAsync(string folder, params string[] packages)
    {
        await _db.InitializeAsync();
        var paths = new GamePaths(_temp.Combine(folder));
        Directory.CreateDirectory(paths.Mods);
        foreach (var name in packages)
        {
            await new PackageBuilder().AddObject().SaveAsync(Path.Combine(paths.Mods, name));
        }

        return (await new LibraryIndexer(new LibraryRepository(_db), new FileRepository(_db)).IndexAsync(paths)).Library.Id;
    }
}
