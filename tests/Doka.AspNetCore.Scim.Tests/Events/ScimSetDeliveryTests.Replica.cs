using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Patch;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string LabelSchema = "urn:example:scim:labels";
    private const string LabelPath = LabelSchema + ":labels";
    private const string LabelSelector = LabelPath + "[value eq \"blue\"]";
    private const string CreateFullEvent = "urn:ietf:params:scim:event:prov:create:full";
    private const string PatchFullEvent = "urn:ietf:params:scim:event:prov:patch:full";

    private static readonly ScimResourceTypeDefinition s_labeledUser = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    LabelSchema,
                    "Labels",
                    [new ScimAttributeDefinition("labels", ScimAttributeType.Text, multiValued: true)]),
                false),
        ]);

    [Fact]
    public async Task Patch_PrimitiveSelectorOnAMultiValuedExtensionAttribute_ReplacesEveryMatchingValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await ArrangeLabeledMemberAsync(host, cancellationToken);

        // Act
        var committed = await PatchBlueLabelsAsync(host, id, cancellationToken);

        // Assert
        Assert.Equal(
            """["red","red","other"]""",
            committed
                .Resource
                .GetProperty(LabelSchema)
                .GetProperty("labels")
                .GetRawText());
    }

    [Theory]
    [InlineData("combined")]
    [InlineData("full-only")]
    public async Task PostPoll_FullRecipient_ReceivesTheSelectorPatchAndConverges(
        string feedId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await ArrangeLabeledMemberAsync(host, cancellationToken);
        var committed = await PatchBlueLabelsAsync(host, id, cancellationToken);
        var expected = committed
            .Resource
            .GetProperty(LabelSchema)
            .GetProperty("labels");

        // Act
        var replica = await ReplicateAsync(host, feedId, cancellationToken);

        // Assert
        AssertReplicatedEvents(replica, id);
        Assert.Equal(LabelSelector, Text(Assert.Single(replica.Operations), "path"));
        Assert.True(JsonElement.DeepEquals(expected, replica.Labels));
    }

    [Fact]
    public async Task PostPoll_BothRecipientsOfOnePatch_ReceiveTheSameTransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await ArrangeLabeledMemberAsync(host, cancellationToken);
        await PatchBlueLabelsAsync(host, id, cancellationToken);

        // Act
        var combined = await ReplicateAsync(host, "combined", cancellationToken);
        var fullOnly = await ReplicateAsync(host, "full-only", cancellationToken);

        // Assert
        Assert.Equal(Assert.IsType<string>(combined.Transaction), Assert.IsType<string>(fullOnly.Transaction));
    }

    private static void AssertReplicatedEvents(
        ReplicaOutcome replica,
        string id
    )
    {
        Assert.All(
            replica.Items,
            item =>
            {
                Assert.Equal(item.Name, Text(item.Claims, "jti"));
                Assert.Equal("/Users/" + id, SubjectUri(item.Claims));
                Assert.Single(
                    item
                        .Claims
                        .GetProperty("events")
                        .EnumerateObject());
            });

        Assert.Equal(2, replica.Items.Count);
        Assert.False(replica.Initial.TryGetProperty("title", out _));
        Assert.IsType<string>(replica.LocalId);
        Assert.IsType<string>(replica.Transaction);
    }

    private static async Task<string> ArrangeLabeledMemberAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        host.Authority.SubjectTypes = [s_labeledUser];
        var input = ScimResourceInputValidator.Parse(
            """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","urn:example:scim:labels"],
                 "userName":"member","title":"private","urn:example:scim:labels":{"labels":["blue","blue","other"]}}
                """u8.ToArray(),
            s_labeledUser);

        var created = await host.Resources.CreateAsync(s_source, s_labeledUser, input, cancellationToken);

        return ResourceId(created.Resource);
    }

    private static Task<ScimResourceSnapshot> PatchBlueLabelsAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        var patch = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = LabelSelector,
                        value = "red",
                    },
                },
            });

        return host.Resources.PatchAsync(
            s_source,
            s_labeledUser,
            id,
            ScimPatchParser.ParseElement(patch, s_labeledUser),
            null,
            cancellationToken);
    }

    /// <summary>Verifies the SETs of one poll page into the outcome and returns their ids to acknowledge.</summary>
    private static string[] ReadReplicaPage(
        JsonElement page,
        ScimSetFeedGrant grant,
        ReplicaOutcome outcome,
        Dictionary<string, JsonElement> events
    )
    {
        List<string> ids = [];
        foreach (var item in page
            .GetProperty("sets")
            .EnumerateObject())
        {
            var claims = ScimSetCodec.Verify(
                Assert.IsType<string>(item.Value.GetString(), exactMatch: false),
                grant.Feed.Issuer,
                grant.Feed.Audience,
                grant.VerificationKey,
                eventPolicy: new ScimSetEventPolicy { RequiresTransaction = true });

            outcome.Items.Add((item.Name, claims));
            ids.Add(item.Name);
            events.Add(
                claims
                    .GetProperty("events")
                    .EnumerateObject()
                    .First()
                    .Name,
                claims);
        }

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        return ids.ToArray();
    }

    private static async Task<ReplicaOutcome> ReplicateAsync(
        SetHost host,
        string feedId,
        CancellationToken cancellationToken
    )
    {
        var type = s_labeledUser;
        var outcome = new ReplicaOutcome();
        var grant = await host.GrantAsync(feedId, ScimSetFeedOperation.Poll, cancellationToken);
        var events = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        string[] acknowledged = [];

        // WHY: A later event of the user follows only once the poller acknowledged the earlier one, as in push.
        do
        {
            var request = JsonSerializer.Serialize(
                new
                {
                    ack = acknowledged,
                    maxEvents = 5,
                    returnImmediately = true,
                });

            using var response = await host.PostJsonAsync("/Events/" + feedId + "/Poll", request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var page = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            acknowledged = ReadReplicaPage(page.RootElement, grant, outcome, events);
        } while (acknowledged.Length != 0);

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder()
            .UseSqlite(connection, provider => provider.UseScim())
            .UseScimStore()
            .Options;

        await using var db = new DbContext(options);
        await db.Database.EnsureCreatedAsync(cancellationToken);
        var replica = new EfScimStore<DbContext>(db, new ScimUserNamePreparation(), TimeProvider.System, []);
        var destination = new ScimProvisioningScope("replica", feedId, "receiver");
        outcome.Initial = events[CreateFullEvent]
            .GetProperty("events")
            .GetProperty(CreateFullEvent)
            .GetProperty("data");

        var copy = await replica.CreateAsync(
            destination,
            type,
            ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(outcome.Initial), type),
            cancellationToken);

        var localId = ResourceId(copy.Resource);
        outcome.LocalId = localId;
        outcome.Transaction = Text(events[PatchFullEvent], "txn");
        var data = events[PatchFullEvent]
            .GetProperty("events")
            .GetProperty(PatchFullEvent)
            .GetProperty("data");

        outcome.Operations.AddRange(
            data
                .GetProperty("Operations")
                .EnumerateArray());

        var operations = ScimPatchParser.ParseElement(data, type);
        await replica.PatchAsync(destination, type, localId, operations, null, cancellationToken);
        await using var read = new DbContext(options);
        var snapshot =
            await new EfScimStore<DbContext>(read, new ScimUserNamePreparation(), TimeProvider.System, []).GetAsync(
                destination,
                type,
                localId,
                cancellationToken);

        outcome.Labels = Assert
            .IsType<ScimResourceSnapshot>(snapshot, exactMatch: false)
            .Resource
            .GetProperty(LabelSchema)
            .GetProperty("labels");

        return outcome;
    }

    private sealed class ReplicaOutcome
    {
        internal List<(string Name, JsonElement Claims)> Items { get; } = [];
        internal List<JsonElement> Operations { get; } = [];
        internal JsonElement Initial { get; set; }
        internal string? LocalId { get; set; }
        internal string? Transaction { get; set; }
        internal JsonElement Labels { get; set; }
    }
}
