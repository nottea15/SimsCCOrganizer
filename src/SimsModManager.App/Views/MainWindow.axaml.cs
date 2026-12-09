using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace SimsModManager.App.Views;

/// <summary>Code-behind for two purely visual things: Ctrl+K focuses search, and picking a filter closes its chip's drop-down.</summary>
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Tunnel: see Ctrl+K before a focused text box or list handles it.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        CloseOnPick(CategoryList, CategoryChip);
        CloseOnPick(CreatorList, CreatorChip);
        CloseOnPick(StatusList, StatusChip);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    // A row click (not the ▸ expander) picks a filter; the drop-down has done its job then.
    private static void CloseOnPick(Control list, Button chip) =>
        list.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button button && button.Classes.Contains("navRow"))
            {
                chip.Flyout?.Hide();
            }
        });
}
