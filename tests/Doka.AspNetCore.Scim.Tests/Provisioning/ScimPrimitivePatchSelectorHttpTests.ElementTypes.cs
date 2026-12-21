using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimPrimitivePatchSelectorHttpTests
{
    private const string StoredGauge = """
        {"schemas":["urn:example:gauge"],"flags":[true,false,true],"counts":[1,2,1],"ratios":[1.5,2.25],
         "moments":["2026-01-01T00:00:00Z","2026-06-01T00:00:00Z"],"blobs":["AAEC","AwQF"],
         "links":["https://a.example/1","https://b.example/2"]}
        """;

    private static readonly ScimResourceTypeDefinition s_gauge = new(
        "Gauge",
        "/Gauges",
        new ScimSchemaDefinition(
            "urn:example:gauge",
            "Gauge",
            [
                new ScimAttributeDefinition("flags", ScimAttributeType.Boolean, multiValued: true),
                new ScimAttributeDefinition("counts", ScimAttributeType.WholeNumber, multiValued: true),
                new ScimAttributeDefinition("ratios", ScimAttributeType.FractionalNumber, multiValued: true),
                new ScimAttributeDefinition("moments", ScimAttributeType.DateTime, multiValued: true),
                new ScimAttributeDefinition("blobs", ScimAttributeType.Binary, multiValued: true),
                new ScimAttributeDefinition(
                    "links",
                    ScimAttributeType.Reference,
                    multiValued: true,
                    referenceTypes: ["external"]),
            ]));

    [Theory]
    [InlineData("flags", """{"op":"replace","path":"flags[value eq true]","value":false}""", "[false,false,false]")]
    [InlineData("counts", """{"op":"remove","path":"counts[value eq 1]"}""", "[2]")]
    [InlineData("counts", """{"op":"replace","path":"counts[value gt 1]","value":5}""", "[1,5,1]")]
    [InlineData("ratios", """{"op":"replace","path":"ratios[value eq 1.50]","value":3.5}""", "[3.5,2.25]")]
    [InlineData(
        "moments",
        """{"op":"remove","path":"moments[value lt \"2026-03-01T00:00:00Z\"]"}""",
        """["2026-06-01T00:00:00Z"]""")]
    [InlineData("blobs", """{"op":"remove","path":"blobs[value eq \"AAEC\"]"}""", """["AwQF"]""")]
    [InlineData(
        "links",
        """{"op":"replace","path":"links[value eq \"https://a.example/1\"]","value":"https://c.example/3"}""",
        """["https://c.example/3","https://b.example/2"]""")]
    public async Task PatchGauge_SelectorOverATypedSimpleList_ChangesTheMatchingValuesOnly(
        string attribute,
        string operation,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_gauge],
        };

        policy.ProvisionedTypes.Add("Gauge");
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var created = await host.ReadAsync(
            HttpMethod.Post,
            "/Gauges",
            HttpStatusCode.Created,
            cancellationToken,
            StoredGauge);

        var id = Assert.IsType<string>(
            created
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        // Act
        var (answerStatus, answer) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Gauges/" + id,
            cancellationToken,
            Patch(operation));

        var after = await host.ReadAsync(HttpMethod.Get, "/Gauges/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answerStatus);
        Assert.Equal(
            expected,
            answer
                .GetProperty(attribute)
                .GetRawText());

        Assert.Equal(
            expected,
            after
                .GetProperty(attribute)
                .GetRawText());

        foreach (var other in after
            .EnumerateObject()
            .Where(member => member.Name != attribute && created.TryGetProperty(member.Name, out _))
            .Where(member => member.Name is not ("meta" or "id")))
        {
            Assert.Equal(
                created
                    .GetProperty(other.Name)
                    .GetRawText(),
                other.Value.GetRawText());
        }
    }
}
