using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Doka.Scim.Accounts.Integrations;

internal static class IntegrationModels
{
    internal const string Extension = "urn:example:params:scim:schemas:extension:directory:2.0:User";
    internal const string LocalLabel = "badgeLabel";
    internal const string SourcePath = Extension + ":" + LocalLabel;
    internal const string Mapping = "directory-profile";
    internal const string Recipient = "staff-directory";

    internal static readonly ScimResourceTypeDefinition User = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Extension,
                    "DirectoryProfile",
                    [new ScimAttributeDefinition(LocalLabel, ScimAttributeType.Text)]),
                false),
        ]);

    internal static readonly ScimProfileProjection<DirectoryProfile> Profile = BuildProfile(SourcePath);

    internal static ScimProfileProjection<DirectoryProfile> BuildProfile(
        string path
    ) => new ScimProfileMap<DirectoryProfile>(User, Mapping, "1")
        .Convert(path, target => target.Label, ConvertLabel)
        .Compile();

    private static string? ConvertLabel(
        JsonElement value
    )
    {
        var label = value
            .GetString()
            ?.Trim()
            .ToUpperInvariant();

        return label?.Length > 32
            ? throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "Directory labels allow up to 32 characters.")
            : label;
    }

    internal static ScimProvisioningScope Subject() => new(
        AccountQuickstart.Tenant,
        AccountQuickstart.Source,
        AccountQuickstart.Actor);

    internal static async Task<DirectoryEntry> ResolveAsync(
        ApplicationDirectory db,
        string id,
        CancellationToken cancellationToken
    ) => await db
            .Entries
            .FindAsync([id], cancellationToken)
            .ConfigureAwait(false)
        ?? db.Add(new DirectoryEntry { Subject = id })
            .Entity;

    internal static async Task CreateTablesAsync(
        DbContext db,
        bool demandEmpty,
        CancellationToken cancellationToken
    )
    {
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (demandEmpty
            && await creator
                .HasTablesAsync(cancellationToken)
                .ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                "Run the example against an empty, pre-created demonstration database.");
        }

        await creator
            .CreateTablesAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
