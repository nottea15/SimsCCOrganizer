using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Views;

public sealed partial class CategoriesView : UserControl
{
    private CategoriesViewModel? _model;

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

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = DataContext as CategoriesViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }
    }

    // Purely visual: a pop-up that opens puts the cursor in its first box, with the text selected for typing over.
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        var box = e.PropertyName switch
        {
            nameof(CategoriesViewModel.IsRenaming) when _model?.IsRenaming == true => RenameBox,
            nameof(CategoriesViewModel.IsAddingNew) when _model?.IsAddingNew == true => NewNameBox,
            _ => null,
        };
        if (box is not null)
        {
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Loaded);
        }
    }
}
