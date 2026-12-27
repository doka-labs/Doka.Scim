using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

internal sealed partial class ScimFileLab
{
    /// <summary>A SCIM client that writes every field of the extra file at the same rank.</summary>
    internal const string ClientChannel = "directory";

    /// <summary>A SCIM client that writes only work emails, at the rank of the extra file.</summary>
    internal const string WorkChannel = "mail-system";

    /// <summary>A SCIM client that writes emails and the locale at a rank above the extra file.</summary>
    internal const string LeadingChannel = "leading";

    /// <summary>A file that writes only the cost center and may read no field.</summary>
    internal const string UnreadingChannel = "payroll-file";

    private const string Emails = "emails";
    private const string WorkEmails = "emails[type eq \"work\"]";
    private const string CostCenter = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:costCenter";

    private static readonly string[] s_sharedUserFields = ["locale", "name", Emails, CostCenter];

    /// <summary>
    ///     An extra file next to SCIM clients that write the same fields at an equal or a higher rank.
    /// </summary>
    private static ScimChannel[] SharedWriters =>
    [
        new(
            ExtraChannel,
            ScimChannelKind.File,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            [],
            [
                new ScimChannelResourceGrant(
                    "User",
                    s_sharedUserFields,
                    s_sharedUserFields,
                    Same(s_sharedUserFields, 1)),
                new ScimChannelResourceGrant(
                    "Group",
                    ["displayName", "members"],
                    ["displayName", "members"],
                    Same(["displayName", "members"], 1)),
            ])
        {
            TenantId = Tenant,
        },
        new(
            ClientChannel,
            ScimChannelKind.Scim,
            ScimTestChannels.All,
            [],
            [
                new ScimChannelResourceGrant(
                    "User",
                    ["userName", "externalId", .. s_sharedUserFields],
                    ["userName", "externalId", .. s_sharedUserFields],
                    Same(s_sharedUserFields, 1)),
                new ScimChannelResourceGrant(
                    "Group",
                    s_groupFields,
                    s_groupFields,
                    Same(["displayName", "members"], 1)),
            ])
        {
            TenantId = Tenant,
        },
        new(
            WorkChannel,
            ScimChannelKind.Scim,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            [],
            [new ScimChannelResourceGrant("User", [WorkEmails], [WorkEmails], Same([WorkEmails], 1))])
        {
            TenantId = Tenant,
        },
        new(
            UnreadingChannel,
            ScimChannelKind.File,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            [],
            [new ScimChannelResourceGrant("User", [], [CostCenter], Same([CostCenter], 1))])
        {
            TenantId = Tenant,
        },
        new(
            LeadingChannel,
            ScimChannelKind.Scim,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            [],
            [
                new ScimChannelResourceGrant(
                    "User",
                    ["locale", Emails],
                    ["locale", Emails],
                    Same(["locale", Emails], 2)),
            ])
        {
            TenantId = Tenant,
        },
    ];

    private static Dictionary<string, int> Same(
        IEnumerable<string> fields,
        int rank
    ) => fields.ToDictionary(field => field, _ => rank, StringComparer.Ordinal);

    /// <summary>Creates a resource through the store as the configured channel.</summary>
    internal async Task<string> CreateAsAsync(
        string channel,
        ScimResourceTypeDefinition type,
        string json,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var created = await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                ChannelScope(channel),
                type,
                ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), type),
                cancellationToken);

        return ScimChannelHarness.Id(created);
    }

    /// <summary>Patches a resource through the store as the configured channel, or without any channel.</summary>
    internal async Task PatchAsAsync(
        string? channel,
        ScimResourceTypeDefinition type,
        string id,
        string operations,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var body = "{\"schemas\":[\"" + ScimMessageUris.PatchOp + "\"],\"Operations\":[" + operations + "]}";
        await scope
            .ServiceProvider
            .GetRequiredService<IScimResourceService>()
            .PatchAsync(
                channel is null
                    ? _scope.WithServiceBase(s_service)
                    : ChannelScope(channel),
                type,
                id,
                ScimPatchParser.Parse(Encoding.UTF8.GetBytes(body), type),
                null,
                cancellationToken);
    }

    /// <summary>Reads the stored origins of a resource as field and channel, in ordinal order.</summary>
    internal async Task<string[]> OriginsAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var key = ScimIdentityReservation.KeyFor(_scope.TenantId, _scope.SourceId, id);
        var rows = await scope
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimFieldOriginRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == key)
            .Select(row => row.Field + "=" + row.ChannelId)
            .ToListAsync(cancellationToken);

        return rows
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Counts the rows of every table, in the order of the table names.</summary>
    internal async Task<string> CountRowsAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = _host.Provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        var sql = context.GetService<ISqlGenerationHelper>();
        var tables = context
            .Model
            .GetEntityTypes()
            .Select(entity => (Name: entity.GetTableName(), Schema: entity.GetSchema()))
            .Where(table => table.Name is not null)
            .Distinct()
            .OrderBy(table => table.Name, StringComparer.Ordinal)
            .ToList();

        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = context.Database.GetDbConnection();
        List<string> counts = [];
        foreach (var (name, schema) in tables)
        {
            // WHY: SQL Server counts in int and the other engines in bigint, so the value is read without a fixed type.
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM " + sql.DelimitIdentifier(name ?? string.Empty, schema);
            var count = await command.ExecuteScalarAsync(cancellationToken);
            counts.Add(name + "=" + Convert.ToString(count, CultureInfo.InvariantCulture));
        }

        return string.Join(' ', counts);
    }

    private ScimProvisioningScope ChannelScope(
        string channel
    ) => _scope
        .WithServiceBase(s_service)
        .WithChannel(
            channel,
            _channels
                .GetRequiredService<ScimChannelRegistry>()
                .FieldsOf(Tenant));
}
