using System.Collections.Concurrent;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimResourceIdAllocatorTests
{
    private const string Opaque = "BuLkId %2F id";

    [Theory]
    [InlineData("12345678-1234-4532-AABC-123456789DEF")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Allocate_NonCanonicalEndpointAppUuid_ThrowsServerErrorBeforePersistence(
        string value
    )
    {
        // Arrange
        var ids = new ScimResourceIdAllocator((_, _, _) => value);

        // Act
        var error = Record.Exception(() => ids.Allocate("tenant", "source", "EndpointApp"));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(500, failure.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a\\b")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(".SEARCH")]
    [InlineData("x\ny")]
    [InlineData("leftbulkIdright")]
    public void Allocate_InvalidHostValue_ThrowsServerErrorBeforePersistence(
        string value
    )
    {
        // Arrange
        var ids = new ScimResourceIdAllocator((_, _, _) => value);

        // Act
        var error = Record.Exception(() => ids.Allocate("tenant", "source", "User"));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(500, failure.Status);
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("u a/#?")]
    public void Allocate_HostValueWithSlash_ReturnsItUnchanged(
        string value
    )
    {
        // Arrange
        var ids = new ScimResourceIdAllocator((_, _, _) => value);

        // Act
        var id = ids.Allocate("tenant", "source", "User");

        // Assert
        Assert.Equal(value, id);
    }

    [Fact]
    public void Allocate_UuidSourceReturningVersionSeven_ReturnsAVersionSevenId()
    {
        // Arrange
        var ids = ScimResourceIdAllocator.FromUuids((_, _, _) => Guid.CreateVersion7());

        // Act
        var id = ids.Allocate("one", "two", "User");

        // Assert
        Assert.Equal(
            7,
            Guid.Parse(id)
                .Version);
    }

    [Fact]
    public void Allocate_UuidSourceReturningTheEmptyUuid_ThrowsScimProtocolException()
    {
        // Arrange
        var ids = ScimResourceIdAllocator.FromUuids((_, _, _) => Guid.Empty);

        // Act
        var error = Record.Exception(() => ids.Allocate("one", "two", "User"));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Allocate_UppercaseUuidUnderAnOpaquePolicy_PreservesTheSpelling()
    {
        // Arrange
        const string uppercase = "12345678-1234-4532-AABC-123456789DEF";
        var ids = new ScimResourceIdAllocator((_, _, _) => uppercase, (_, _) => true);

        // Act
        var id = ids.Allocate("one", "two", "EndpointApp");

        // Assert
        Assert.Equal(uppercase, id);
    }

    [Fact]
    public void Allocate_OpaqueIdForTheTrustedEndpoint_ReturnsTheOpaqueId()
    {
        // Arrange
        var generator = TrustingOneEndpoint();

        // Act
        var id = generator.Allocate("one", "trusted", "EndpointApp");

        // Assert
        Assert.Equal(Opaque, id);
    }

    [Theory]
    [InlineData("two", "trusted")]
    [InlineData("one", "other")]
    public void Allocate_OpaqueEndpointAppIdForAnUntrustedEndpoint_ThrowsScimProtocolException(
        string tenant,
        string source
    )
    {
        // Arrange
        var generator = TrustingOneEndpoint();

        // Act
        var error = Record.Exception(() => generator.Allocate(tenant, source, "EndpointApp"));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Theory]
    [InlineData("Group")]
    [InlineData("User")]
    [InlineData("Device")]
    [InlineData("CustomerAsset")]
    public void Allocate_OpaqueIdOfAnotherTypeForAnUntrustedEndpoint_ReturnsTheOpaqueId(
        string type
    )
    {
        // Arrange
        var generator = TrustingOneEndpoint();

        // Act
        var id = generator.Allocate("two", "other", type);

        // Assert
        Assert.Equal(Opaque, id);
    }

    [Fact]
    public void Allocate_HostValueWithALoneSurrogate_ThrowsScimProtocolException()
    {
        // Arrange
        var ids = new ScimResourceIdAllocator((_, _, _) => new string((char)0xd800, 1));

        // Act
        var error = Record.Exception(() => ids.Allocate("one", "two", "User"));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Allocate_DefaultAcrossParallelCallers_ReturnsDistinctCanonicalVersionFourIds()
    {
        // Arrange
        var ids = new ConcurrentBag<string>();

        // Act
        Parallel.For(
            0,
            256,
            index => ids.Add(
                ScimResourceIdAllocator.Default.Allocate(
                    "tenant",
                    "source",
                    index % 2 == 0
                        ? "EndpointApp"
                        : "User")));

        // Assert
        Assert.All(
            ids,
            id =>
            {
                var uuid = Guid.ParseExact(id, "D");
                Assert.Equal(4, uuid.Version);
                Assert.Equal(uuid.ToString("D"), id);
                Assert.Contains(id[19], "89ab".ToCharArray());
            });

        Assert.Distinct(ids, StringComparer.Ordinal);
        Assert.Equal(256, ids.Count);
    }

    private static ScimResourceIdAllocator TrustingOneEndpoint() => new(
        (_, _, _) => Opaque,
        (tenant, source) => (tenant, source) == ("one", "trusted"));
}
