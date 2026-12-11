using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Views;

/// <summary>
/// Code-behind only for what XAML can't express: telling rows when they're on screen (so cards load and release
/// their thumbnails), reporting the width the cards have, and turning mouse clicks with Ctrl/Shift into selection
/// calls. Every decision is made by <see cref="LibraryViewModel"/>.
/// </summary>
public sealed partial class LibraryView : UserControl
{
    // Which row each live container shows. Containers are recycled while scrolling, so this is how a row learns it
    // went off screen.
    private readonly Dictionary<Control, LibraryRow> _realized = [];

    public LibraryView()
    {
        InitializeComponent();
        RowList.ContainerPrepared += OnContainerPrepared;
        RowList.ContainerClearing += OnContainerClearing;
        RowList.SizeChanged += (_, e) => ReportWidth(e.NewSize.Width);
        RowList.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble);

        // Tunnel runs before the menu's own (bubbling) handler, so marking the event handled keeps the menu shut.
        RowList.AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Tunnel);
    }

    // The grid's menu is about cards: not on a group header or empty space, unless there's a selection to act on
    // (the keyboard's menu key has no card under it).
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var onCard = (e.Source as StyledElement)?.DataContext is CardViewModel;
        if (!onCard && ViewModel is not { SelectedItems.Count: > 0 })
        {
            e.Handled = true;
        }
    }

    // The "Move to category…" picker's search box takes the keyboard as soon as it shows.
    private void OnPickerSearchAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            Dispatcher.UIThread.Post(() => box.Focus());
        }
    }

    private LibraryViewModel? ViewModel => DataContext as LibraryViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        ReportWidth(RowList.Bounds.Width);
    }

    private void ReportWidth(double width)
    {
        if (ViewModel is { } vm && width > 0)
        {
            vm.AvailableWidth = width;
        }
    }

    private void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container.DataContext is LibraryRow row)
        {
            if (_realized.Remove(e.Container, out var previous))
            {
                previous.Unrealize();
            }

            _realized[e.Container] = row;
            row.Realize();
        }
    }

    private void OnContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (_realized.Remove(e.Container, out var row))
        {
            row.Unrealize();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var row in _realized.Values)
        {
            row.Unrealize();
        }

        _realized.Clear();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Every control inside a card inherits the card's DataContext, so this finds the card from any click in it.
        if (ViewModel is not { } vm || (e.Source as StyledElement)?.DataContext is not CardViewModel card)
        {
            return;
        }

        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            vm.PrepareContextMenu(card); // the context menu then opens on its own
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var toggle = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        vm.Click(card, toggle, range: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        RowList.Focus(); // so Ctrl+A and Escape reach the library's key bindings
        e.Handled = true;
    }
}
