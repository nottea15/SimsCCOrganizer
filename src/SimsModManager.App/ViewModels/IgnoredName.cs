using CommunityToolkit.Mvvm.Input;

namespace SimsModManager.App.ViewModels;

/// <summary>A name marked "Not a creator", shown as a chip in the Unknown panel; ↺ restores it.</summary>
public sealed record IgnoredName(string Name, IAsyncRelayCommand RestoreCommand);
