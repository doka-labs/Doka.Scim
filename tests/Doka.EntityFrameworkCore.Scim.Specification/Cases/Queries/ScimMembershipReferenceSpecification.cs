namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipReferenceSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimMembershipReferenceSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    /// <summary>
    /// Builds a search for one page of ten resources whose reference attribute matches the comparison.
    /// </summary>
    private static ScimIdentitySearchRequest ReferenceSearch(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string path,
        string op,
        string literal
    )
    {
        var expression = path + ".$ref " + op + " " + JsonSerializer.Serialize(literal);
        if (!ScimFilterParser.TryParse(expression, out var filter, out _))
        {
            throw new InvalidOperationException("The reference filter does not parse.");
        }

        return new ScimIdentitySearchRequest(
            scope,
            type,
            filter,
            null,
            false,
            1,
            10,
            true,
            null,
            (_, _) => true,
            null);
    }

    private static bool IsCountThrough(
        string sql,
        string table
    ) => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase) && sql.Contains(table, StringComparison.Ordinal);

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");

    private static string SingleReference(
        ScimResourceSnapshot? snapshot,
        string attribute
    ) => (snapshot ?? throw new InvalidOperationException("The resource is not readable."))
        .Resource
        .GetProperty(attribute)
        .EnumerateArray()
        .Single()
        .GetProperty("$ref")
        .GetString()
        ?? throw new InvalidOperationException("The reference has no value.");
}
