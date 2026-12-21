namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Current scoped authorization and feasibility information. Collections contain only authorized rule names,
///     field paths and reason codes.
/// </summary>
[PublicAPI]
public sealed record ScimResumeAnalysis(
    long DecisionRevision,
    long TargetRevision,
    string? Incarnation,
    string? Configuration,
    IReadOnlyList<string> Grants,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> RequiredAdapters,
    IReadOnlyList<string> Effects,
    bool PriorEffectsFenced
);
