namespace SimsModManager.Core.Operations;

/// <summary>
/// The pre-flight checks found reasons not to start (the game is running, a file is missing, …). Nothing was
/// persisted and nothing on disk changed. <see cref="Reasons"/> are short sentences for the user.
/// </summary>
public sealed class OperationRefusedException : Exception
{
    public OperationRefusedException(IReadOnlyList<string> reasons)
        : base(reasons.Count == 1 ? reasons[0] : $"{reasons[0]} (and {reasons.Count - 1} more)")
    {
        Reasons = reasons;
    }

    public OperationRefusedException()
        : this(["The operation was refused."])
    {
    }

    public OperationRefusedException(string message)
        : this([message])
    {
    }

    public OperationRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Reasons = [message];
    }

    public IReadOnlyList<string> Reasons { get; }
}
