using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Views;

public sealed partial class CategoriesView : UserControl
{
    public CategoriesView() => InitializeComponent();

    // Purely visual: opened from a sidebar row's pencil, the list starts at that row.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is CategoriesViewModel { Focused: { } row })
        {
            Dispatcher.UIThread.Post(() => RowsList.ContainerFromItem(row)?.BringIntoView(), DispatcherPriority.Loaded);
        }
    }
}
