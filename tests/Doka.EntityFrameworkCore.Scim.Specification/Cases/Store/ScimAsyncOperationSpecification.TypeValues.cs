using System.Buffers.Text;
using Doka.Scim.Protocol.Conditions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncOperationSpecification<TServer>
{
    private const string Carol = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"carol","emails":[
        {"type":"other","value":"c@other.example"},{"type":"work","value":"c@work.example"}]}
        """;

    [Theory]
    [DatabaseLines]
    public async Task ReadResult_OfAChannelGrantedOneTypeValue_CarriesOnlyTheElementsOfThatType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var emails = await CompletedEmailsAsync(host, ["userName", "emails[type eq \"work\"]"], cancellationToken);

        // Assert
        Assert.Equal(["c@work.example"], emails);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadResult_OfAChannelGrantedTheWholeAttribute_CarriesTheElementsOfEveryType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);

        // Act
        var emails = await CompletedEmailsAsync(host, ["userName", "emails"], cancellationToken);

        // Assert
        Assert.Equal(["c@other.example", "c@work.example"], emails);
    }

    /// <summary>
    ///     Accepts a creation of a channel that writes the user name and every email and reads the given fields,
    ///     completes it and returns the email values of its result.
    /// </summary>
    private static async Task<string[]> CompletedEmailsAsync(
        ScimAdapterHost host,
        string[] reads,
        CancellationToken cancellationToken
    )
    {
        using var channel = new Channel(host.Provider, true);
        var services = new ServiceCollection();
        services.AddScimTestBudget();
        services.AddLogging();
        services.AddScimChannels(
            ScimResourceCatalog.Standard,
            channels => channels.Add(
                new ScimChannel(
                    "async-client",
                    ScimChannelKind.Scim,
                    ScimTestChannels.All,
                    [],
                    [new ScimChannelResourceGrant(ScimIdentityResourceTypes.User.Name, reads, ["userName", "emails"])])
                {
                    TenantId = ScimResourceOperationValues.Scope.TenantId,
                }));

        services.AddSingleton<IScimChannelResolver>(new SwitchingChannel { Mapped = "async-client" });
        await using var provider = services.BuildServiceProvider();
        channel.Channels = provider;
        var accepted = await AcceptAsync(channel, ScimResourceOperationValues.RespondAsync, cancellationToken, Carol);
        await channel
            .Executor()
            .RunPassAsync(cancellationToken);

        var result = await ReadResultAsync(
            channel,
            accepted.Accepted?.Transaction,
            ScimHttpMethods.Get,
            cancellationToken);

        var representation = Assert.IsType<ScimSelectedRepresentation>(result.Representation);
        var token = Encoding.UTF8.GetString(representation.Body);
        using var document = JsonDocument.Parse(
            Base64Url.DecodeFromChars(
                token
                    .Split('.')[1]));

        return Find(document.RootElement, "emails")
            .EnumerateArray()
            .Select(email => email
                    .GetProperty("value")
                    .GetString()
                ?? string.Empty)
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Finds the first member of the name in a JSON document, depth first.</summary>
    private static JsonElement Find(
        JsonElement value,
        string name
    )
    {
        var pending = new Stack<JsonElement>();
        pending.Push(value);
        while (pending.TryPop(out var current))
        {
            if (current.ValueKind == JsonValueKind.Object)
            {
                foreach (var member in current.EnumerateObject())
                {
                    if (member.NameEquals(name))
                    {
                        return member.Value;
                    }

                    pending.Push(member.Value);
                }
            }
            else if (current.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in current.EnumerateArray())
                {
                    pending.Push(item);
                }
            }
        }

        throw new InvalidOperationException("The asynchronous result carries no " + name + ".");
    }
}
