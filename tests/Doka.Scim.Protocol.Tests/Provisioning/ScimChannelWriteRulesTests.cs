using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Provisioning;
using Doka.Scim.Protocol.Tests.Channels;

namespace Doka.Scim.Protocol.Tests.Provisioning;

public sealed class ScimChannelWriteRulesTests
{
    private static readonly ScimChannelField s_userName = new(ScimIdentitySchemas.User.Id, "userName");

    [Theory]
    [InlineData(null, null)]
    [InlineData("file", 1)]
    [InlineData("hr", 1)]
    [InlineData("hr", 0)]
    public void Rank_OriginThatDoesNotOutrankTheChannel_ComparesNoValue(
        string? origin,
        int? rank
    )
    {
        // Arrange
        var names = new CountingNames();

        // Act
        var ranking = Rank(names, origin, rank);

        // Assert
        Assert.Equal(new ScimFieldOrigin("file", 1), ranking.Origins[s_userName]);
        Assert.Equal(0, names.Comparisons);
    }

    [Fact]
    public void Rank_OriginOfAHigherRank_ComparesTheValuesAndKeepsTheEqualOne()
    {
        // Arrange
        var names = new CountingNames();

        // Act
        var ranking = Rank(names, "hr", 2);

        // Assert
        Assert.Equal(
            s_userName,
            Assert.Single(ranking.Kept)
                .Field);

        Assert.NotEqual(0, names.Comparisons);
    }

    /// <summary>Ranks a write of the file channel that sends another spelling of the stored userName.</summary>
    private static ScimChannelRanking Rank(
        CountingNames names,
        string? origin,
        int? rank
    )
    {
        var scope = new ScimProvisioningScope("tenant", "source", "actor").WithChannel(
            "file",
            ScimChannelTesting.Fields("tenant", Channel("file", 1), Channel("hr", 2)));

        var sent = JsonSerializer.SerializeToElement(new { userName = "Alice" });
        var changes = ScimChannelFieldChanges.Read(
            ScimIdentityResourceTypes.User,
            JsonSerializer.SerializeToElement(new { userName = "alice" }),
            sent);

        Dictionary<ScimChannelField, ScimFieldOrigin> origins = [];
        if (origin is not null)
        {
            origins.Add(s_userName, new ScimFieldOrigin(origin, rank));
        }

        return ScimChannelWriteRules.Rank(
            scope,
            ScimIdentityResourceTypes.User,
            changes,
            origins,
            ScimChannelSubmission.FromBody(ScimIdentityResourceTypes.User, sent, sent),
            new ScimFilterEvaluator(names));
    }

    private static ScimChannel Channel(
        string id,
        int rank
    ) => new(
        id,
        ScimChannelKind.Scim,
        ScimChannelOperations.Patch,
        [ScimChannelCallerMatch.ByIssuer("issuer", "azp", id)],
        [
            new ScimChannelResourceGrant(
                ScimResourceTypeNames.User,
                ["userName"],
                ["userName"],
                new Dictionary<string, int>(StringComparer.Ordinal) { ["userName"] = rank }),
        ])
    {
        TenantId = "tenant",
    };

    /// <summary>Counts the comparison keys the evaluator requests.</summary>
    private sealed class CountingNames : IScimUserNamePreparation
    {
        private readonly ScimUserNamePreparation _inner = new();

        internal int Comparisons { get; private set; }

        public bool TryGetComparisonKey(
            string value,
            [NotNullWhen(true)] out string? key
        )
        {
            Comparisons++;

            return _inner.TryGetComparisonKey(value, out key);
        }

        public bool TryGetFragmentComparisonKey(
            string value,
            [NotNullWhen(true)] out string? key
        ) => _inner.TryGetFragmentComparisonKey(value, out key);
    }
}
