using JetBrains.Annotations;

namespace Doka.Scim.Conformance.Tests;

// WHY: System.Text.Json creates these records from the catalog files.
/// <summary>
///     The obligations of one RFC, or of one Internet-Draft named by its versioned draft name, grouped by the
///     sections of its text.
/// </summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ConformanceDocument(
    string Title,
    string Source,
    string Sha256,
    IReadOnlyList<ConformanceSection> Sections,
    int? Rfc = null,
    string? Draft = null
)
{
    /// <summary>Gets the file name and statement id prefix: <c>rfc1234</c> or the draft name.</summary>
    internal string FileName => Draft ?? $"rfc{Rfc}";

    /// <summary>Gets the name a reader sees: <c>RFC 1234</c> or the draft name.</summary>
    internal string Label => Draft ?? $"RFC {Rfc}";

    /// <summary>Gets the kind of document a reader opens: <c>RFC</c> or <c>draft</c>.</summary>
    internal string Kind => Draft is null
        ? "RFC"
        : "draft";

    internal string Page => Draft is null
        ? $"https://www.rfc-editor.org/rfc/rfc{Rfc}.html"
        : $"https://datatracker.ietf.org/doc/html/{Draft}";

    internal IEnumerable<ConformanceObligation> Obligations => Sections.SelectMany(section => section.Obligations);
}

/// <summary>One section of the RFC text, in the order of the RFC.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ConformanceSection(
    string Number,
    string Title,
    string Link,
    IReadOnlyList<int> Lines,
    string Kind,
    IReadOnlyList<ConformanceObligation> Obligations
);

/// <summary>
/// One statement of the RFC with its applicability, the tests referenced for it and, where the provider handles a
/// case of an applicable statement differently, a note that names the behavior and its reason.
/// </summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ConformanceObligation(
    string Id,
    IReadOnlyList<int> Lines,
    string Strength,
    string Role,
    string Statement,
    bool Applies,
    IReadOnlyList<string> Tests,
    string? Reason = null,
    string? Note = null,
    ConformanceReview? Review = null
);

/// <summary>
/// The recorded proof review of an applicable statement: its date, the verdict proven or not-proven and the digest of
/// the content it judged.
/// </summary>
/// <remarks>
/// WHY: The members are optional so that an incomplete review is loaded and reported by its
/// statement, instead of failing every conformance test while the catalog is read.
/// </remarks>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ConformanceReview(
    string? Date = null,
    string? Verdict = null,
    string? Digest = null
);
