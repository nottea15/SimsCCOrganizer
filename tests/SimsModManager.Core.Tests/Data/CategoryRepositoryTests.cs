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

        await _categories.SaveNamesAsync(library, new CategoryCatalog([new(Cas, "CAS", "C"), new(Hair, "Hairstyles")]), Now);

        var catalog = await _categories.GetAsync(library);
        Assert.Equal([new CategoryName(Cas, "CAS", "C"), new CategoryName(Hair, "Hairstyles")], catalog.Names);
        Assert.True((await _categories.GetAsync(other)).IsEmpty);
    }

    [Fact]
    public async Task Saving_ReplacesTheNames_AndAResetLeavesNoRowBehind()
    {
        var library = await LibraryAsync("The Sims 4");
        await _categories.SaveNamesAsync(library, new CategoryCatalog([new(Cas, "CAS"), new(Hair, "Hairstyles")]), Now);

        await _categories.SaveNamesAsync(library, new CategoryCatalog([new(Hair, "Long hair")]), Now);

        Assert.Equal([new CategoryName(Hair, "Long hair")], (await _categories.GetAsync(library)).Names);
        await _categories.SaveNamesAsync(library, CategoryCatalog.Default, Now);
        Assert.Equal(0, await _db.RunAsync(c => Dapper.SqlMapper.ExecuteScalarAsync<int>(c, "SELECT COUNT(*) FROM categories"), default));
    }

    [Fact]
    public async Task NamesWithProblems_AreRefused()
    {
        var library = await LibraryAsync("The Sims 4");

        await Assert.ThrowsAsync<ArgumentException>(() => _categories.SaveNamesAsync(library, new CategoryCatalog([new(Cas, "Tray")]), Now));
        Assert.True((await _categories.GetAsync(library)).IsEmpty);
    }

    private async Task<long> LibraryAsync(string folder)
    {
        await _db.InitializeAsync();
        var paths = new GamePaths(_temp.Combine(folder));
        Directory.CreateDirectory(paths.Mods);
        return (await new LibraryIndexer(new LibraryRepository(_db), new FileRepository(_db)).IndexAsync(paths)).Library.Id;
    }
}
