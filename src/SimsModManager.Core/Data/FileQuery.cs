using SimsModManager.Core.Classification;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Data;

/// <summary>
/// Filters for <see cref="FileRepository.QueryAsync"/>. Every filter is optional; set ones are combined with AND.
/// Results are paged (<see cref="Limit"/>/<see cref="Offset"/>) because a library can hold 100k files.
/// </summary>
public sealed record FileQuery
{
    public Category? Category { get; init; }
    public CasSubcategory? CasSubcategory { get; init; }
    public long? CreatorId { get; init; }

    /// <summary>Case-insensitive (all of Unicode) substring of the path. <c>%</c> and <c>_</c> are matched literally.</summary>
    public string? Search { get; init; }

    /// <summary>Only files with any of these problems. <see cref="FileProblems.None"/> = no filter.</summary>
    public FileProblems AnyProblem { get; init; } = FileProblems.None;

    public int Limit { get; init; } = 500;
    public int Offset { get; init; }
}
