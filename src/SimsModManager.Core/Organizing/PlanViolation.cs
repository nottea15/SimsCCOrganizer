namespace SimsModManager.Core.Organizing;

/// <summary>A broken rule in a plan: which, where (a root-relative path), and a sentence for the user.</summary>
public sealed record PlanViolation(PlanRule Rule, string Path, string Message);
