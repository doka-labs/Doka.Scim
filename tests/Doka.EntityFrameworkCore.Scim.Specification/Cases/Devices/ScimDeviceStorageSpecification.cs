namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Storage and search of the attributes that only devices and endpoint apps have, on the engine of the test
///     application.
/// </summary>
public abstract partial class ScimDeviceStorageSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimDeviceStorageSpecification(
        TServer server
    ) : base(server) { }

    private async Task<ScimDeviceStorageLab> StartAsync(
        int databaseLevel,
        int efLevel,
        bool withRoutes = true
    )
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);

        return await ScimDeviceStorageLab.StartAsync(database, cancellationToken, withRoutes);
    }

    private static string[] Sorted(
        params string[] ids
    ) => ids
        .Order(StringComparer.Ordinal)
        .ToArray();
}
