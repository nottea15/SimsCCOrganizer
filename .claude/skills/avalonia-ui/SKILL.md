---
name: avalonia-ui
description: Use before creating or changing anything in src/SimsModManager.App — Avalonia 12 XAML views, ViewModels (CommunityToolkit.Mvvm), styles/design tokens, bindings, virtualized lists, thumbnails, dialogs, or Avalonia.Headless tests. Covers project conventions, the patterns to use and the mistakes to avoid.
---

# Avalonia UI in this project

Target: **Avalonia 12.x on .NET 10**, Fluent theme, CommunityToolkit.Mvvm. Avalonia 12 is recent, so check APIs against the official v12 docs (docs.avaloniaui.net) before relying on v11-era blog posts. If an API doesn't compile, look up its v12 replacement rather than guessing.

## Non-negotiables (from CLAUDE.md)
- Every `.axaml` root and every `DataTemplate` has **`x:DataType`** (compiled bindings). No reflection bindings.
- Views have no business logic. ViewModels have no references to `Control`, `Window`, `TopLevel` or `Bitmap` *creation from paths*. Go through services.
- Never block the UI thread. Async commands and `IProgress<T>` for long work.

## File/naming conventions
- `Views/FooView.axaml` + `Views/FooView.axaml.cs` ↔ `ViewModels/FooViewModel.cs`. `ViewLocator` resolves by name (`ViewModel` → `View`).
- Windows: `FooWindow.axaml`. Reusable pieces: `Views/Controls/`.
- Styles: `Styles/Tokens.axaml` (colors, radii, spacing, font sizes as resources) and `Styles/Controls/*.axaml` (per-control styles). They are merged in `App.axaml`.

## ViewModel pattern (CommunityToolkit.Mvvm)
```csharp
public sealed partial class LibraryViewModel(ILibraryQueryService query, ILogger<LibraryViewModel> log) : ViewModelBase
{
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial GroupBy GroupBy { get; set; } = GroupBy.Creator;

    public ObservableCollection<LibraryRow> Rows { get; } = [];

    partial void OnSearchTextChanged(string value) => _ = ReloadCommand.ExecuteAsync(null); // debounce in real code

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ReloadAsync(CancellationToken ct)
    {
        var rows = await query.GetRowsAsync(new(SearchText, GroupBy), ct); // runs off the UI thread inside the service
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);                                // we're back on the UI thread after await
    }
}
```
- Partial properties (`public partial T X { get; set; }`) are the current Toolkit style. Use `[NotifyPropertyChangedFor]` and `[NotifyCanExecuteChangedFor]` for dependent state.
- Large lists: build a new list off-thread and **replace** the collection (or use a range-replace helper). Don't add 10k items one by one on the UI thread.

## View pattern
```xml
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:vm="using:SimsModManager.App.ViewModels"
             x:Class="SimsModManager.App.Views.LibraryView"
             x:DataType="vm:LibraryViewModel">
  <DockPanel>
    <TextBox DockPanel.Dock="Top" Text="{Binding SearchText}" Watermark="Search CC…" Classes="search"/>
    <ListBox ItemsSource="{Binding Rows}">
      <ListBox.ItemsPanel><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></ListBox.ItemsPanel>
      <ListBox.DataTemplates>
        <DataTemplate DataType="vm:GroupHeaderRow"> … </DataTemplate>
        <DataTemplate DataType="vm:CardRow"> … </DataTemplate>
      </ListBox.DataTemplates>
    </ListBox>
  </DockPanel>
</UserControl>
```

## Library grid with group headers (virtualized)
Avalonia has no built-in virtualizing wrap panel with group headers. **Flatten** the groups into rows instead:
- `GroupHeaderRow` (creator name, badge, confidence)
- `CardRow` (N `CardViewModel`s, where N = available width / card width)

These go in a `VirtualizingStackPanel`. Recompute N when the width changes; the view reports its width to the ViewModel through a bound property. Only visible rows get realized, so 20k items stay smooth.

This is built: `Views/LibraryView` (`ItemsControl` + `VirtualizingStackPanel` inside a `ScrollViewer` with horizontal scrolling disabled; each `CardRow` is a `UniformGrid`). The view tells rows when they are on screen (`ContainerPrepared` / `ContainerClearing` → `Realize` / `Unrealize`), and that is what loads and releases thumbnails. Cost to know: `ItemsControl` clears a recycled container's content, so every row that comes on screen rebuilds its cards' controls (~25 per card). Keep the card template lean: no per-card `ContextMenu` (one on the list instead), no hidden extras that could be one control.

## Styling (CSS mental model)
- Selectors: `Button.primary`, `Border.card:pointerover`, `ListBoxItem:selected /template/ ContentPresenter`.
- Tokens as resources: `<Color x:Key="Primary">#16B47E</Color>`, `<SolidColorBrush x:Key="PrimaryBrush" Color="{StaticResource Primary}"/>`, `<CornerRadius x:Key="RadiusLg">12</CornerRadius>`.
- Use `{DynamicResource}` for anything theme-dependent (light/dark) and `{StaticResource}` for constants.
- Match `design/ui-mockup.html`. Its `:root` CSS variables are the source of truth for token values.
- Category colors: CAS = pink, Build/Buy = blue, Script = violet, Tuning = amber, Problems = red.

## Thumbnails
- `IThumbnailCache.AcquireAsync(item, width, ct)` returns a `ThumbnailLease`: the shared `Bitmap` plus a release. The ViewModel shows `lease.Bitmap` and disposes the lease when the card leaves the screen (`CardViewModel`) or the selection changes (`DetailsViewModel`). Never dispose the `Bitmap` itself: the cache does, once it is evicted **and** unleased.
- Decoding happens off the UI thread at display size (`Bitmap.DecodeToWidth`). The bytes come from Core's `ThumbnailStore` disk cache (`%LocalAppData%/SimsModManager/thumbs`, keyed by content hash).
- Cancel loads for rows that scroll out of view, and give back a lease that arrives after the card left.

## Dialogs & navigation
- `IDialogService.ShowAsync<TResult>(DialogViewModel)` opens a modal `Window` owned by the main window. Use the storage provider (`TopLevel.StorageProvider`) for folder pickers, and only inside the service.
- The wizard is one `OrganizeWizardViewModel` holding a `CurrentStep` (a ViewModel), rendered by `ContentControl Content="{Binding CurrentStep}"` + `ViewLocator`.

## Threading
- After `await` in a ViewModel method started from the UI, you're back on the UI thread.
- From a true background callback, use `Dispatcher.UIThread.Post(...)` or `await Dispatcher.UIThread.InvokeAsync(...)`.
- `Progress<T>` created on the UI thread raises its callbacks on the UI thread. Prefer it.

## Testing
- ViewModels: plain xUnit with NSubstitute mocks for the services.
- Views: `Avalonia.Headless` through `tests/SimsModManager.App.Tests/Headless/AvaloniaSession` (we're on xUnit 2, so no `[AvaloniaFact]`). Put the class in `[Collection("Avalonia")]`, take `AvaloniaSession` in the constructor, and write `public Task X() => avalonia.RunAsync(async () => { … })`. Create the view, set the DataContext, `window.Show()`, `Dispatcher.UIThread.RunJobs()`, then assert on controls. Run with `SMM_SNAPSHOT_DIR=<folder>` to save `CaptureRenderedFrame()` PNGs and compare them with the mockup.
- Shell flows: `ShellHarness` gives a `MainWindowViewModel` on real Core services, a temp DB and a synthetic sandbox.

## Theme gotchas (Fluent2, v12)
- Style app controls through opt-in classes (`Button.primary`, …), not bare type selectors, or theme-internal buttons change too.
- Hover/pressed/disabled colors live on `/template/ ContentPresenter#PART_ContentPresenter`; set ours there too, after the theme in `App.axaml`.
- `TextBox.Watermark` is now `PlaceholderText`; `Bitmap.Save` takes `PngBitmapEncoderOptions`.
- XML comments can't contain `--`: write CSS variable names without their dashes in `.axaml` comments.
- Style classes are global: check `Styles/` before naming a class. `TextBlock.label` already exists (small bold caps); reusing it for sidebar labels made every row bold. Name classes after their component (`navLabel`, `cardName`).
- Templates used by more than one view live in `Styles/Templates.axaml` as `{StaticResource}` (e.g. `NavRowTemplate`, shared by the sidebar and the filter chips).

## Common mistakes to avoid
- Missing `x:DataType`, which silently falls back to reflection or fails to build. Always set it, including on nested `DataTemplate`s.
- Binding to a method or a field. Bind only to properties or commands.
- Forgetting `ItemsPanel` virtualization, or putting the list inside a `StackPanel` (infinite height **kills virtualization**). A plain `ItemsControl` has no scroller of its own, so wrap it in exactly one `ScrollViewer`; don't wrap a `ListBox` (which has one) in another.
- Creating `Bitmap`s on every scroll without disposing them.
- Using `async void` anywhere except event handlers.
