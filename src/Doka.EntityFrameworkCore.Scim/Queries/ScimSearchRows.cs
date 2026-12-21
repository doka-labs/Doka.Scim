namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The composed queries of one search page.</summary>
/// <param name="Resources">The resources of the requested inventory.</param>
/// <param name="Sorted">The authorized rows with every sort key attached.</param>
/// <param name="Matches">The authorized rows without sort joins, used for counts and limits.</param>
/// <param name="WireBranches">The branches whose version value is read from the wire representation.</param>
internal sealed record ScimSearchRows(
    IQueryable<ScimResourceRecord> Resources,
    IQueryable<ScimSearchRow> Sorted,
    IQueryable<ScimSearchRow> Matches,
    ScimSearchBranch[] WireBranches
);
