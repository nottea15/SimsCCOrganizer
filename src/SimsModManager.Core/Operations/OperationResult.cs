namespace SimsModManager.Core.Operations;

/// <summary>
/// How a run ended. <paramref name="Error"/> is set when <paramref name="Status"/> is <see cref="OperationStatus.Failed"/>
/// (or a roll back stopped): the message of the step that failed.
/// </summary>
public sealed record OperationResult(long OperationId, OperationStatus Status, string? Error)
{
    public bool Succeeded => Status is OperationStatus.Done or OperationStatus.RolledBack;
}
