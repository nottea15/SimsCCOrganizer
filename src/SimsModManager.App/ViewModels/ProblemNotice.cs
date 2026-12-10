using SimsModManager.Core.Operations;

namespace SimsModManager.App.ViewModels;

/// <summary>What the Problems page's notice can undo: a fix batch, or a conflict marked "Not a problem".</summary>
public sealed record ProblemNotice(string Text, OperationRecord? Operation = null, string? DismissedConflict = null);
