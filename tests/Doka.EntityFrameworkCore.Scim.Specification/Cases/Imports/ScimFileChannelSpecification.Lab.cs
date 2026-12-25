using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimFileChannelSpecification<TServer>
{
    /// <summary>
    /// Maps number to the key, login to userName, given to name.givenName and active to active for Users, and id to
    /// the key, name to displayName and members to the member keys for Groups.
    /// </summary>
    private static ScimFileChannel Definition(
        ScimSourceRemoval removal = ScimSourceRemoval.Deactivate,
        double? share = 0.2,
        int minimum = 100
    ) => new(
        ScimFileLab.MainChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimFileLab.UserType,
                [
                    new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                    new ScimImportField(["given"], new ScimFilterPath(null, "name", "givenName")),
                    new ScimImportField(["active"], new ScimFilterPath(null, "active", null)),
                ]),
            ["number"]),
        removal,
        new ScimFileResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.Group,
                [new ScimImportField(["name"], new ScimFilterPath(null, "displayName", null))]),
            ["id"],
            memberKeysField: ["members"]),
        share,
        minimum);

    private static ScimSourceRow User(
        long position,
        string number,
        string login,
        bool active = true
    ) => new(
        position,
        JsonSerializer.SerializeToElement(
            new
            {
                number,
                login,
                given = "Given " + number,
                active,
            }));

    private static ScimSourceRow Group(
        long position,
        string id,
        string name,
        params string[] members
    ) => new(
        position,
        JsonSerializer.SerializeToElement(
            new
            {
                id,
                name,
                members,
            }));

    private static ScimSourceSnapshot Snapshot(
        ScimSourceRow[] users,
        ScimSourceRow[]? groups = null
    ) => new(users, groups ?? []);

    private static Task<ScimSourceSyncReport> RunAsync(
        ScimFileLab lab,
        ScimSourceSnapshot snapshot,
        ScimSourceSyncMode mode,
        CancellationToken cancellationToken,
        ScimFileChannel? definition = null
    ) => lab.RunAsync(definition ?? Definition(), snapshot, mode, cancellationToken);

    /// <summary>Lists the position and outcome of every row result, in report order.</summary>
    private static (long Position, ScimSourceSyncOutcome Outcome)[] Rows(
        ScimSourceSyncReport report
    ) => report
        .Results
        .Select(result => (result.Position, result.Outcome))
        .Where(result => result.Position is not null)
        .Select(result => (result.Position ?? 0, result.Outcome))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Lists the kind and outcome of every removal result, in report order.</summary>
    private static (ScimSourceSyncKind Kind, ScimSourceSyncOutcome Outcome)[] Removals(
        ScimSourceSyncReport report
    ) => report
        .Results
        .Where(result => result.Position is null)
        .Select(result => (result.Kind, result.Outcome))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string Id(
        ScimSourceSyncReport report,
        long position,
        ScimSourceSyncKind kind = ScimSourceSyncKind.User
    ) => report.Results.Single(result => result.Kind == kind && result.Position == position)
            .ResourceId
        ?? throw new InvalidOperationException("The arranged row has no resource.");

    /// <summary>Reads the stored resources of the inventory, of one type or of every type, ordered by id.</summary>
    private static Task<IReadOnlyList<(string ResourceId, string ResourceType, string? ExternalId, long Revision)>>
        ReadAsync(
            ScimFileLab lab,
            ScimResourceTypeDefinition? type,
            CancellationToken cancellationToken
        ) => lab.ReadAsync(type, cancellationToken);

    private static Task<JsonElement> GetAsync(
        ScimFileLab lab,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    ) => lab.GetAsync(
        type == ScimIdentityResourceTypes.User
            ? ScimFileLab.UserType
            : type,
        id,
        cancellationToken);

    /// <summary>Reads the member ids of a Group, ordered.</summary>
    private static async Task<string[]> MembersAsync(
        ScimFileLab lab,
        string id,
        CancellationToken cancellationToken
    )
    {
        var group = await GetAsync(lab, ScimIdentityResourceTypes.Group, id, cancellationToken);

        return group.TryGetProperty("members", out var members)
            ? members
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString())
                .OfType<string>()
                .Order(StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : [];
    }
}
