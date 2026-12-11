using Avalonia.Controls;
using Avalonia.Controls.Templates;
using SimsModManager.App.ViewModels;
using SimsModManager.App.Views;

namespace SimsModManager.App;

/// <summary>
/// Picks the view for a ViewModel shown in a <c>ContentControl</c> (e.g. the shell's overlay). An explicit
/// list instead of the template's name-based reflection: the compiler checks every pair, and nothing breaks
/// when the app is trimmed at publish time. Add a line here for each new swappable screen.
/// </summary>
public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param) => param switch
    {
        FirstRunViewModel => new FirstRunView(),
        ScanProgressViewModel => new ScanProgressView(),
        OrganizeWizardViewModel => new OrganizeWizardView(),
        CreatorReviewViewModel => new CreatorReviewView(),
        OrganizePreviewViewModel => new OrganizePreviewView(),
        OrganizeApplyViewModel => new OrganizeApplyView(),
        MergeDialogViewModel => new MergeDialogView(),
        CategoriesViewModel => new CategoriesView(),
        _ => new TextBlock { Text = $"No view registered for {param?.GetType().Name}" },
    };

    public bool Match(object? data) => data is ViewModelBase;
}
