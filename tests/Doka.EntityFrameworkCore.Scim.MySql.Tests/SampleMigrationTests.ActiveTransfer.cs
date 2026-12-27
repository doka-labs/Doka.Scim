using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Delivery;
using Doka.Scim.ReferenceHost;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class SampleMigrationTests
{
    [Fact]
    public async Task MigrateAsync_ActiveTransferOfTheFirstBuild_ReachesTheOwnerAfterTheUpgrade()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = _server.CreateMariaDbDatabase("migration_transfer");
        await database.StartAsync(cancellationToken);
        var owner = new ScimFdoDeliveryLab.Owner();
        await using var host = CreateTransferHost(owner, database.GetConnectionString());
        await using var scope = host.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ReferenceContext>();
        await db.Database.MigrateAsync(cancellationToken);
        await CreateDeviceWithVoucherAsync(services, cancellationToken);

        // WHY: The way back to the schema of the first build takes the columns away that this build does not know, and
        // leaves every other column of the transfer and of its message filled.
        await db
            .GetService<IMigrator>()
            .MigrateAsync(
                db
                    .Database
                    .GetMigrations()
                    .First(),
                cancellationToken);

        // Act
        await db.Database.MigrateAsync(cancellationToken);

        // Assert
        await using var restarted = host.CreateAsyncScope();
        var progress = await restarted
            .ServiceProvider
            .GetServices<IScimDeliveryRegistration>()
            .Single()
            .Resolve(restarted.ServiceProvider)
            .DispatchAsync(cancellationToken);

        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(
            ScimFdoDeliveryLab.Voucher,
            Assert.Single(owner.Imports)
                .Voucher);
    }

    private static Task<ScimResourceSnapshot> CreateDeviceWithVoucherAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        const string fdo = "urn:ietf:params:scim:schemas:extension:fido-device-onboard:2.0:Device";
        var type = ScimDeviceResourceTypes.Device;
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { type.BaseSchema.Id, fdo },
                ["active"] = true,
                [fdo] = new { fdoVoucher = ScimFdoDeliveryLab.Voucher },
            });

        return services
            .GetRequiredService<IScimResourceService>()
            .CreateAsync(
                ScimFdoDeliveryLab.Scope,
                type,
                ScimResourceInputValidator.Parse(body, type),
                cancellationToken);
    }

    private ServiceProvider CreateTransferHost(
        ScimFdoDeliveryLab.Owner owner,
        string connection
    )
    {
        var prefix = Prefix("reference");
        var keys = new ScimFdoLabKeyRing();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IDataProtectionProvider>(keys);
        services.AddSingleton<IScimDeviceCredentialProtection, ScimDeviceCredentialProtection>();
        services.AddSingleton<IScimFdoTransferProtection>(new ScimFdoTransferProtection(keys));
        services.AddDbContext<ReferenceContext>(builder => builder.UseScimMySql(connection, prefix, _server.Version));
        services.AddSingleton(TimeProvider.System);
        services.AddScimResourceStore<ReferenceContext>(prefix);
        services.AddSingleton(owner);
        services.AddScimFdoOwner<ReferenceContext, ScimFdoDeliveryLab.Owner>(
            new ScimFdoOwnerRoute(
                ScimFdoDeliveryLab.Scope.TenantId,
                ScimFdoDeliveryLab.Scope.SourceId,
                "fdo-owner",
                "voucher",
                2));

        return services.BuildServiceProvider();
    }
}
