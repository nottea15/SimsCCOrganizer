namespace SimsModManager.Core.Operations;

/// <summary>
/// One step of a plan, before it's persisted. Paths are relative to the Sims 4 root ("Mods\CC\a.package"),
/// except locations the app owns (its trash), which are absolute. Directory steps use only <paramref name="Source"/>.
/// A <see cref="StepAction.Trash"/> step has no <paramref name="Target"/> yet: the journal picks it when it
/// persists the batch, because the trash folder is named after the batch's id.
/// </summary>
public sealed record PlannedStep(StepAction Action, string Source, string? Target = null);
