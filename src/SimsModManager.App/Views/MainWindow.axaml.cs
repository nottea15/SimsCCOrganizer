using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace SimsModManager.App.Views;

/// <summary>Code-behind for one purely visual thing: Ctrl+K focuses search.</summary>
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Tunnel: see Ctrl+K before a focused text box or list handles it.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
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
}
