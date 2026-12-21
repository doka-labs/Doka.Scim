namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The inventory of the activation race cases: two groups and one user without a conflict, and the three writes
/// that would each create one.
/// </summary>
internal sealed record ScimEntraRaceInventory(
    string Team,
    string Other,
    string User
)
{
    internal const string Source = "idp";
    internal const string Create = "create";
    internal const string Rename = "rename";
    internal const string Emails = "emails";
    internal const string BusyDetail = "The provisioning inventory is busy.";

    internal static async Task<ScimEntraRaceInventory> SeedAsync(
        ScimEntraRuleHost host,
        CancellationToken cancellationToken
    ) => new(
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Team"), Source, cancellationToken),
        await host.CreateAsync("Groups", ScimEntraRuleHost.Group("Other"), Source, cancellationToken),
        await host.CreateAsync(
            "Users",
            ScimEntraRuleHost.User("demo", """[{"type":"work","value":"first@example.org"}]"""),
            Source,
            cancellationToken));

    internal static string Detail(
        string operation
    ) => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Create] = ScimEntraRuleHost.GroupDetail,
        [Rename] = ScimEntraRuleHost.GroupDetail,
        [Emails] = ScimEntraRuleHost.EmailDetail,
    }[operation];

    internal Task<(HttpStatusCode Status, JsonElement Body)> WriteAsync(
        ScimEntraRuleHost host,
        string operation,
        CancellationToken cancellationToken
    ) => operation switch
    {
        Create => host.SubmitAsync(
            HttpMethod.Post,
            "Groups",
            ScimEntraRuleHost.Group("TEAM"),
            Source,
            cancellationToken),
        Rename => host.SubmitAsync(
            HttpMethod.Put,
            "Groups/" + Other,
            ScimEntraRuleHost.Group("TEAM"),
            Source,
            cancellationToken),
        _ => host.SubmitAsync(
            HttpMethod.Patch,
            "Users/" + User,
            ScimEntraRuleHost.Patch("add", "emails", """[{"type":"work","value":"second@example.org"}]"""),
            Source,
            cancellationToken),
    };

    /// <summary>The conflicts a scan reports once the write of <paramref name="operation" /> is stored.</summary>
    internal ScimEntraConflictResource[] ConflictsAfter(
        string operation,
        JsonElement written
    ) => new Dictionary<string, Func<ScimEntraConflictResource[]>>(StringComparer.Ordinal)
    {
        [Create] = () => GroupConflicts(written),
        [Rename] = () => GroupConflicts(written),
        [Emails] = () => [new ScimEntraConflictResource(ScimEntraConflict.UserWorkEmails, User)],
    }[operation]();

    /// <summary>
    /// Deactivates the profile and activates it again; activation is the only operation that scans the whole
    /// inventory, so the second activation shows whether the first one left a conflict behind.
    /// </summary>
    internal static async Task<ScimEntraChange> ActivateAgainAsync(
        ScimEntraRuleHost host,
        long revision,
        CancellationToken cancellationToken
    )
    {
        var admin = ScimEntraRuleHost.Admin(Source);
        if (!(await host.ChangeAsync(admin, "entra", revision, false, cancellationToken)).Accepted)
        {
            throw new InvalidOperationException("The profile could not be deactivated.");
        }

        return await host.ChangeAsync(admin, "entra", revision + 1, true, cancellationToken);
    }

    private ScimEntraConflictResource[] GroupConflicts(
        JsonElement written
    )
    {
        var id = written
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The written group has no id.");

        return new[] { Team, id }
            .Order(StringComparer.Ordinal)
            .Select(group => new ScimEntraConflictResource(ScimEntraConflict.GroupDisplayName, group))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
