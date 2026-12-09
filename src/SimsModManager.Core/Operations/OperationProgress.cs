namespace SimsModManager.Core.Operations;

/// <summary>Live progress of a running batch: steps finished out of the total, and the path being worked on.</summary>
public sealed record OperationProgress(int Done, int Total, string? CurrentPath);
