using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Views;

public partial class CreatorReviewView : UserControl
{
    /// <summary>The Unknown panel's width when it isn't widened (the mockup's).</summary>
    private const double PanelWidth = 360;

    private CreatorReviewViewModel? _review;

    public CreatorReviewView()
    {
        InitializeComponent();

        // Tunnelling: this sees the press before the file's tick box does, so Shift-click can take it over.
        AddHandler(PointerPressedEvent, OnFilePressed, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch(DataContext as CreatorReviewViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(DataContext as CreatorReviewViewModel);
    }

    // The ViewModel outlives the view (the wizard keeps it), so let go of it when the view leaves the window.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Watch(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Watch(CreatorReviewViewModel? review)
    {
        if (_review is not null)
        {
            _review.PropertyChanged -= OnReviewPropertyChanged;
        }

        _review = review;
        if (_review is not null)
        {
            _review.PropertyChanged += OnReviewPropertyChanged;
            SizePanel(_review.IsUnknownWide);
        }
    }

    /// <summary>
    /// Widen / Narrow: purely layout, so it lives here. The panel takes what the table can spare (the table keeps its
    /// minimum width), or goes back to its usual width; a width dragged with the splitter is replaced either way.
    /// </summary>
    private void OnReviewPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CreatorReviewViewModel.IsUnknownWide) && _review is not null)
        {
            SizePanel(_review.IsUnknownWide);
        }
    }

    private void SizePanel(bool wide)
    {
        var columns = ReviewGrid.ColumnDefinitions;
        columns[0].Width = wide ? new GridLength(2, GridUnitType.Star) : GridLength.Star;
        columns[2].Width = wide ? new GridLength(3, GridUnitType.Star) : new GridLength(PanelWidth);
    }

    /// <summary>The picker opens ready to type.</summary>
    private void OnPickerSearchAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            Dispatcher.UIThread.Post(() => box.Focus());
        }
    }

    /// <summary>Shift-click in a creator's file list ticks the range from the last file clicked.</summary>
    private void OnFilePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Source is not Visual source)
        {
            return;
        }

        var file = source.GetSelfAndVisualAncestors().OfType<Control>().Select(c => c.DataContext).OfType<CreatorFileViewModel>().FirstOrDefault();
        if (file?.Row is { } row)
        {
            row.SelectRangeTo(file);
            e.Handled = true;
        }
    }
}
