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
    public CreatorReviewView()
    {
        InitializeComponent();

        // Tunnelling: this sees the press before the file's tick box does, so Shift-click can take it over.
        AddHandler(PointerPressedEvent, OnFilePressed, RoutingStrategies.Tunnel);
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
