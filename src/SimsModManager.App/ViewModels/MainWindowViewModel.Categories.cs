using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using SimsModManager.Core.Categories;
using SimsModManager.Core.Data;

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

    /// <summary>The names the library shows now.</summary>
    internal CategoryLabels CategoryNames => _names;

    private void SubscribeCategories() => Sidebar.CategoriesRequested += (_, key) => OpenCategoriesCommand.Execute(key);

    /// <summary>Opens Categories as the overlay, at <paramref name="focus"/>'s row when given.</summary>
    [RelayCommand]
    private async Task OpenCategoriesAsync(CategoryKey? focus)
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

            var screen = CreateCategories(library, saved, focus);
            screen.Closed += (_, _) => Overlay = null;
            Overlay = screen;
            if (await screen.Result is not null)
            {
                await ReloadAfterRenameAsync(library);
            }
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

    private CategoriesViewModel CreateCategories(LibraryInfo library, CategoryCatalog current, CategoryKey? focus) =>
        new(current, _items, catalog => categoryRepository.SaveNamesAsync(library.Id, catalog, time.GetUtcNow().UtcDateTime, _lifetime.Token), focus);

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
