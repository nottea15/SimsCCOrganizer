using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Data;
using SimsModManager.Core.Game;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// The Categories screen (design/categories.html, Feature C): opened from the sidebar's pencil and "Manage categories…",
/// or over the organize wizard. Saving changes no files; the library reloads so every label shows the new names.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private IReadOnlyList<LibraryItem> _items = [];
    private CategoryLabels _names = CategoryLabels.Default;
    private bool _categoriesOpen;

    // Counts saved category assignments (and categories made by "Move to category…"). A reload that read them before a
    // newer change reads them again (ShowLibraryAsync), like locks.
    private int _assignmentGeneration;

    // One category save at a time: each reads what's there before writing, so two quick clicks could otherwise write
    // in the wrong order and the earlier choice would win. Not disposed, like _lifetime: an assignment still running
    // after Dispose may release it, and a SemaphoreSlim whose wait handle is never asked for holds nothing to free.
    private readonly SemaphoreSlim _assignGate = new(1, 1);

    /// <summary>The names the library shows now.</summary>
    internal CategoryLabels CategoryNames => _names;

    private void SubscribeCategories()
    {
        Sidebar.CategoriesRequested += (_, key) => OpenCategoriesCommand.Execute(key);
        Library.CategoryFolderRequested += (_, request) => OpenCategoryFolderCommand.Execute(request);
        Library.CategoryAssignRequested += (_, request) => LastOperation = AssignCategoryAsync(request);
        Details.CategoryAssignRequested += (_, request) => LastOperation = AssignCategoryAsync(request);
    }

    /// <summary>Opens Categories as the overlay, at <paramref name="focus"/>'s row when given.</summary>
    [RelayCommand]
    private Task OpenCategoriesAsync(CategoryKey? focus) => OpenCategoriesAtAsync(focus, pendingFolder: null);

    /// <summary>
    /// A library folder header's "Use as category folder…" (pick the category on the screen), or "Change…" on a
    /// category's own folder (opens at that category).
    /// </summary>
    [RelayCommand]
    private Task OpenCategoryFolderAsync(CategoryFolderRequest request) => OpenCategoriesAtAsync(request.Focus, request.Folder);

    private async Task OpenCategoriesAtAsync(CategoryKey? focus, string? pendingFolder)
    {
        // One at a time, including the reload after a save: until it ends the shell's names may be the old ones.
        if (CurrentLibrary is not { } library || Overlay is not null || IsWorking || _categoriesOpen)
        {
            return;
        }

        _categoriesOpen = true;
        try
        {
            // From the database, not the shell's copy: saving replaces every name, so starting from stale names would
            // undo a rename that was saved while the library was still reloading (or whose reload failed).
            CategoryCatalog saved;
            try
            {
                saved = await categoryRepository.GetAsync(library.Id, _lifetime.Token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Problem = $"The category names couldn't be read: {e.Message}";
                LogCategoriesFailed(logger, e);
                return;
            }

            if (Overlay is not null)
            {
                return;
            }

            var screen = CreateCategories(library, saved, focus, pendingFolder);
            screen.Closed += (_, _) => Overlay = null;
            Overlay = screen;
            if (await screen.Result is not null)
            {
                await ReloadAfterRenameAsync(library);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The app is closing: the read or reload stops, and there is nothing left to show.
        }
        finally
        {
            _categoriesOpen = false;
        }
    }

    /// <summary>A Categories screen for the organize wizard: the preview plans again with the saved names.</summary>
    private async Task<CategoryCatalog?> EditCategoriesInWizardAsync(OrganizeWizardViewModel wizard, CategoryCatalog current)
    {
        if (CurrentLibrary is not { } library)
        {
            return null;
        }

        var screen = CreateCategories(library, current, focus: null);
        screen.Closed += (_, _) => wizard.Sheet = null;
        wizard.Sheet = screen;
        var saved = await screen.Result;
        if (saved is not null)
        {
            wizard.CategoriesChanged = true; // closing the wizard reloads the library with the new names
        }

        return saved;
    }

    private CategoriesViewModel CreateCategories(LibraryInfo library, CategoryCatalog current, CategoryKey? focus, string? pendingFolder = null) =>
        new(current, _items, catalog => categoryRepository.SaveAsync(library.Id, catalog, time.GetUtcNow().UtcDateTime, _lifetime.Token), focus)
        {
            ModsPath = new GamePaths(library.RootPath).Mods,
            MaxDepth = library.MaxPackageDepth >= 0 ? library.MaxPackageDepth : ResourceCfg.DefaultMaxPackageDepth,
            Dialogs = dialogs,
            PendingFolder = pendingFolder,
        };

    /// <summary>
    /// "Move to category…" and "Reset" (Feature D): saves which category the files are in, making a new category of the
    /// user's own first when asked, then reloads so every view shows it. No file moves; Undo puts back what was before.
    /// </summary>
    internal async Task AssignCategoryAsync(CategoryAssignRequest request, bool offerUndo = true)
    {
        if (CurrentLibrary is not { } library || request.FileIds.Count == 0)
        {
            return;
        }

        try
        {
            var ct = _lifetime.Token;
            IReadOnlyDictionary<long, CategoryKey> before;
            CategoryCatalog catalog;
            CategoryKey? key;
            int count;
            await _assignGate.WaitAsync(ct);
            try
            {
                var now = time.GetUtcNow().UtcDateTime;
                before = await categoryRepository.AssignmentsAsync(library.Id, ct);
                catalog = await categoryRepository.GetAsync(library.Id, ct);
                key = request.Key;
                if (request.NewName is { } name)
                {
                    var tops = catalog.Customs.Count(e => e.Parent is null);
                    var withNew = catalog.With(new CategoryEntry(CategoryKey.Custom(-1), name, Color: CategoryColors.All[tops % CategoryColors.All.Count]));
                    var saved = await categoryRepository.SaveAsync(library.Id, withNew, now, ct);
                    _assignmentGeneration++;
                    key = saved.Customs.First(e => !catalog.Knows(e.Key)).Key;
                    catalog = saved;
                }

                count = await categoryRepository.AssignAsync(library.Id, request.FileIds, key, now, ct);
                _assignmentGeneration++;
            }
            finally
            {
                _assignGate.Release();
            }

            // Outside the gate: a reload that read before a newer save reads again (_assignmentGeneration).
            await ReloadAfterRenameAsync(library);
            if (!offerUndo || count == 0)
            {
                return;
            }

            var files = count == 1 ? "1 file" : $"{count:N0} files";
            var notice = key is { } chosen
                ? $"Put {files} in “{new CategoryLabels(catalog).Of(chosen)}”. {(count == 1 ? "It moves" : "They move")} to its folder next time you organize."
                : $"{(count == 1 ? "1 file is" : $"{count:N0} files are")} back in the category the app detected.";
            Library.ShowNotice(notice, () => RestoreAssignmentsAsync(library, request.FileIds, before));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Problem = $"The category couldn't be saved: {e.Message}";
            LogCategoriesFailed(logger, e);
        }
    }

    // Undo: each file back in the category it had before (or none).
    private async Task RestoreAssignmentsAsync(LibraryInfo library, IReadOnlyList<long> fileIds, IReadOnlyDictionary<long, CategoryKey> before)
    {
        try
        {
            await _assignGate.WaitAsync(_lifetime.Token);
            try
            {
                var now = time.GetUtcNow().UtcDateTime;
                foreach (var group in fileIds.GroupBy(id => before.TryGetValue(id, out var key) ? key : (CategoryKey?)null))
                {
                    await categoryRepository.AssignAsync(library.Id, [.. group], group.Key, now, _lifetime.Token);
                }
            }
            finally
            {
                _assignGate.Release();
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Problem = $"The categories couldn't be put back: {e.Message}";
            LogCategoriesFailed(logger, e);
        }

        _assignmentGeneration++; // some may have been put back even when one failed
        await ReloadAfterRenameAsync(library);
    }

    private async Task ReloadAfterRenameAsync(LibraryInfo library)
    {
        try
        {
            await ShowLibraryAsync(library);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Problem = $"The library couldn't be reloaded: {e.Message}";
            LogCategoriesFailed(logger, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Reading or reloading the category names failed")]
    private static partial void LogCategoriesFailed(ILogger logger, Exception exception);
}
