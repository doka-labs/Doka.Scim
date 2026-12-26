using Lab = Doka.EntityFrameworkCore.Scim.Specification.ScimManufacturerPolicyLab;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimManufacturerSpecification<TServer>
{
    // WHY: Moving the first device off the shared address leaves both racing creations as the only claimants.
    private const string MovedAddress = "C2:00:00:00:00:FE";

    private const string OtherIrk = "0123456789ABCDEFFEDCBA9876543210";

    [Theory]
    [DatabaseLines]
    public async Task Post_SameAddressInAnotherCollection_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth(Lab.Mac));

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth(Lab.Mac.ToLowerInvariant()),
            collection: "Sensors");

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_SameAddressInAnotherSourceOfTheTenant_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth(Lab.Mac));

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: "other");

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Put_SameAndNewAddress_Return200(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth(Lab.Mac));

        // Act
        var same = await lab.SendAsync(HttpMethod.Put, Lab.Bluetooth(Lab.Mac), lab.IdOf("one"));
        var moved = await lab.SendAsync(HttpMethod.Put, Lab.Bluetooth(MovedAddress), lab.IdOf("one"));

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (same.Status, moved.Status));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_AddressOfADeletedDevice_Returns201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth(Lab.Mac));
        await lab.SendAsync(HttpMethod.Delete, id: lab.IdOf("one"));

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac), source: "other");

        // Assert
        Assert.Equal(HttpStatusCode.Created, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_IrkAfterTheTagKeyWasLost_Returns503AndCreatesNoNewKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab
            .Db
            .Set<ScimIndexKeyEnvelope>()
            .ExecuteDeleteAsync(cancellationToken);

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk),
            source: Lab.TypedSource);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.False(
            await lab
                .Db
                .Set<ScimIndexKeyEnvelope>()
                .AnyAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_FirstIrkAfterAnUnusedTagKeyWasLost_Returns201WithANewKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk), Lab.TypedSource);
        await lab.SendAsync(HttpMethod.Delete, id: lab.IdOf("one"), source: Lab.TypedSource);
        await lab
            .Db
            .Set<ScimIndexKeyEnvelope>()
            .ExecuteDeleteAsync(cancellationToken);

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth("42:01:02:9A:5F:02", true, Lab.Irk),
            source: Lab.TypedSource);

        // Assert
        Assert.Equal(HttpStatusCode.Created, reply.Status);
        Assert.True(
            await lab
                .Db
                .Set<ScimIndexKeyEnvelope>()
                .AnyAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_ConcurrentDuplicates_CreateOneAndRejectOneForUniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth(Lab.Mac));
        await lab.SendAsync(HttpMethod.Put, Lab.Bluetooth(MovedAddress), lab.IdOf("one"));

        // Act
        var replies = await Task.WhenAll(
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac)),
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac.ToLowerInvariant()), collection: "Sensors"));

        // Assert
        Assert.Single(replies, reply => reply.Status == HttpStatusCode.Created);
        Assert.Single(replies, reply => reply is { Status: HttpStatusCode.Conflict, Error: "uniqueness" });
        Assert.Empty(lab.Failures);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_ConcurrentDuplicates_JournalOnlyTheCreation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("one", Lab.Bluetooth(Lab.Mac));
        await lab.SendAsync(HttpMethod.Put, Lab.Bluetooth(MovedAddress), lab.IdOf("one"));
        var journal = await lab.CountJournalAsync();

        // Act
        await Task.WhenAll(
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac)),
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac.ToLowerInvariant()), collection: "Sensors"));

        // Assert
        Assert.Equal(journal + 1, await lab.CountJournalAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_SameIrkInAnotherCase_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("resolvable", Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk));

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth("42:00:01:09:CB:19", true, Lab.Irk.ToLowerInvariant()));

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_AnotherIrk_Returns201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("resolvable", Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk));

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:01:09:CB:19", true, OtherIrk));

        // Assert
        Assert.Equal(HttpStatusCode.Created, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_IrkThatIsNoQualifiedKey_Returns400InvalidValue(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth("42:00:01:09:CB:19", true, "not-a-qualified-key"));

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, "invalidValue"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_PrefixedSameIrkThroughTheHostCodec_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, true, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("resolvable", Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk));

        // Act
        var reply = await lab.SendAsync(
            HttpMethod.Post,
            Lab.Bluetooth("42:00:01:09:CB:19", true, "fixture:" + Lab.Irk));

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_IrkOnAHostWithoutIndexKeyProtection_Returns503(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(
            host.Configure,
            false,
            host.ConfigureShared,
            cancellationToken,
            withIndexKeys: false);

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk));

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_DevicesWithAnIrk_StoreTheIrkNeitherAsAnAttributeNorInTheJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("resolvable", Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk));

        // Act
        await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:01:09:CB:19", true, Lab.Irk.ToLowerInvariant()));

        // Assert
        Assert.False(
            await lab
                .Db
                .Set<ScimAttributeRecord>()
                .AnyAsync(row => row.TextValue == Lab.Irk, cancellationToken));

        var released = await lab
            .Db
            .Set<ScimJournalEntry>()
            .Select(item => EF.Property<string?>(item, "ReleasedValues"))
            .ToListAsync(cancellationToken);

        Assert.All(released, value => Assert.DoesNotContain(Lab.Irk, value ?? "", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_DppDevicesWithoutAnAddress_Return201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var first = await lab.SendAsync(HttpMethod.Post, Lab.Wifi(null));
        var second = await lab.SendAsync(HttpMethod.Post, Lab.Wifi(null));

        // Assert
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.Status, second.Status));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_DppAddressInAnotherCase_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        await lab.CreateAsync("wifi", Lab.Wifi(Lab.Mac));

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Wifi(Lab.Mac.ToLowerInvariant()));

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_ConcurrentDuplicatesInTwoSources_CreateOneAndRejectOneForUniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var replies = await Task.WhenAll(
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac)),
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth(Lab.Mac.ToLowerInvariant()), source: "other"));

        // Assert
        Assert.Single(replies, reply => reply.Status == HttpStatusCode.Created);
        Assert.Single(replies, reply => reply is { Status: HttpStatusCode.Conflict, Error: "uniqueness" });
        Assert.Empty(lab.Failures);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_ConcurrentIrksInTwoSources_CreateOneAndRejectOneForUniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // WHY: The first IRK of a tenant creates the tenant's tag key; this case races two claims under that key.
        await lab.CreateAsync("seed", Lab.Bluetooth("42:00:02:00:00:01", true, OtherIrk));

        // Act
        var replies = await Task.WhenAll(
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk)),
            lab.SendAsync(
                HttpMethod.Post,
                Lab.Bluetooth("42:00:01:09:CB:19", true, Lab.Irk.ToLowerInvariant()),
                source: "other"));

        // Assert
        Assert.Single(replies, reply => reply.Status == HttpStatusCode.Created);
        Assert.Single(replies, reply => reply is { Status: HttpStatusCode.Conflict, Error: "uniqueness" });
        Assert.Empty(lab.Failures);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_SameIrkAfterAnUnrelatedPatchOfItsDevice_Returns409Uniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);
        var rpa = await lab.CreateAsync("resolvable", Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk));
        await lab.PatchAsync(rpa, "network", Rename);

        // Act
        var reply = await lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:01:09:CB:19", true, Lab.Irk));

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, "uniqueness"), (reply.Status, reply.Error));
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_ConcurrentFirstSameIrkInTwoSources_CreateOneAndRejectOneForUniqueness(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var replies = await Task.WhenAll(
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk)),
            lab.SendAsync(
                HttpMethod.Post,
                Lab.Bluetooth("42:00:01:09:CB:19", true, Lab.Irk.ToLowerInvariant()),
                source: "other"));

        // Assert
        Assert.Single(replies, reply => reply.Status == HttpStatusCode.Created);
        Assert.Single(replies, reply => reply is { Status: HttpStatusCode.Conflict, Error: "uniqueness" });
        Assert.Empty(lab.Failures);
    }

    [Theory]
    [DatabaseLines]
    public async Task Post_ConcurrentFirstDifferentIrksInTwoSources_CreateBoth(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = new ScimIsolatedHost(database);
        await using var lab = await Lab.StartAsync(host.Configure, false, host.ConfigureShared, cancellationToken);

        // Act
        var replies = await Task.WhenAll(
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:00:9F:7F:AA", true, Lab.Irk)),
            lab.SendAsync(HttpMethod.Post, Lab.Bluetooth("42:00:01:09:CB:19", true, OtherIrk), source: "other"));

        // Assert
        Assert.All(replies, reply => Assert.Equal(HttpStatusCode.Created, reply.Status));
        Assert.Empty(lab.Failures);
    }
}
