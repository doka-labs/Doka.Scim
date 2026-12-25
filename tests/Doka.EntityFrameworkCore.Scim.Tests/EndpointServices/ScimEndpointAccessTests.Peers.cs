namespace Doka.EntityFrameworkCore.Scim.Tests.EndpointServices;

public sealed partial class ScimEndpointAccessTests
{
    [Theory]
    [InlineData("read", true)]
    [InlineData("control", true)]
    [InlineData("configure", false)]
    public async Task TryUseAsync_AggregatedMembersWithDifferentPermissions_AdmitsOnlyTheirUnion(
        string permission,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = new Host(keys)
        {
            Name = "CN=Client,O=Operator",
            Second = Id with { EndpointApp = "app-2" },
            Aggregate = true,
            GrantSecondToken = true,
            FirstPermissions = ["read"],
            SecondPermissions = ["control"],
        };

        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "valid", Access with { Permission = permission }, cancellationToken);

        // Assert
        Assert.Equal(expected, admitted);
    }

    [Theory]
    [InlineData("NoAttestation")]
    [InlineData("OtherRequest")]
    [InlineData("NoConnection")]
    [InlineData("OtherTenant")]
    [InlineData("OtherService")]
    public async Task FromTerminatorAsync_AttestationForAnotherContext_ReturnsNoPeer(
        string difference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var terminator = new Terminator(evidence => difference switch
        {
            "NoAttestation" => null,
            "OtherRequest" => evidence with { ReceivingRequest = Guid.NewGuid() },
            "NoConnection" => evidence with { Connection = Guid.Empty },
            "OtherTenant" => evidence with { Tenant = "other" },
            "OtherService" => evidence with { Service = "other" },
            _ => throw new ArgumentOutOfRangeException(nameof(difference)),
        });

        // Act
        using var peer = await ScimEndpointPeer.FromTerminatorAsync(
            Access,
            Guid.NewGuid(),
            terminator,
            cancellationToken);

        // Assert
        Assert.Null(peer);
    }

    [Fact]
    public async Task FromTerminatorAsync_EmptyReceivingRequest_ReturnsNoPeer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var peer = await ScimEndpointPeer.FromTerminatorAsync(
            Access,
            Guid.Empty,
            new Terminator(evidence => evidence),
            cancellationToken);

        // Assert
        Assert.Null(peer);
    }

    private sealed class Terminator : IScimEndpointTerminator
    {
        private readonly Func<ScimEndpointAttestation, ScimEndpointAttestation?> _alter;

        public Terminator(
            Func<ScimEndpointAttestation, ScimEndpointAttestation?> alter
        )
        {
            _alter = alter;
        }

        public async Task<ScimEndpointAttestation?> VerifyAsync(
            ScimEndpointAccess access,
            Guid receivingRequest,
            CancellationToken cancellationToken
        ) => await new Proxy(null).VerifyAsync(access, receivingRequest, cancellationToken) is { } evidence
            ? _alter(evidence)
            : null;
    }
}
