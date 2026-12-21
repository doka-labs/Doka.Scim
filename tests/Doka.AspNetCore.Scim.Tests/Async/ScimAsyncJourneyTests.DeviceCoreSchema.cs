namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData(
        "Device",
        "groups",
        "complex",
        true,
        false,
        null,
        "readOnly",
        null)]
    [InlineData(
        "Device",
        "groups.value",
        "string",
        false,
        false,
        true,
        "readOnly",
        "none")]
    [InlineData(
        "Device",
        "groups.$ref",
        "reference",
        false,
        false,
        true,
        "readOnly",
        "none")]
    [InlineData(
        "Device",
        "groups.display",
        "string",
        false,
        false,
        false,
        "readOnly",
        "none")]
    [InlineData(
        "Device",
        "groups.type",
        "string",
        false,
        false,
        false,
        "readOnly",
        "none")]
    [InlineData(
        "EndpointApp",
        "groups",
        "complex",
        true,
        false,
        null,
        "readOnly",
        null)]
    [InlineData(
        "EndpointApp",
        "groups.value",
        "string",
        false,
        false,
        true,
        "readOnly",
        "none")]
    [InlineData(
        "EndpointApp",
        "groups.$ref",
        "reference",
        false,
        false,
        true,
        "readOnly",
        "none")]
    [InlineData(
        "EndpointApp",
        "groups.display",
        "string",
        false,
        false,
        false,
        "readOnly",
        "none")]
    [InlineData(
        "EndpointApp",
        "groups.type",
        "string",
        false,
        false,
        false,
        "readOnly",
        "none")]
    [InlineData(
        "EndpointApp",
        "certificateInfo",
        "complex",
        false,
        false,
        null,
        "readWrite",
        null)]
    [InlineData(
        "EndpointApp",
        "certificateInfo.subjectName",
        "string",
        false,
        false,
        false,
        "readWrite",
        "none")]
    public async Task GetSchema_CoreDeviceAttribute_PublishesGroupAndCertificateCharacteristics(
        string resourceType,
        string path,
        string type,
        bool multiValued,
        bool required,
        bool? caseExact,
        string mutability,
        string? uniqueness
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var schema = "urn:ietf:params:scim:schemas:core:2.0:" + resourceType;

        // Act
        using var response = await SendAsync(HttpMethod.Get, "Schemas/" + schema, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(text);
        var descriptor = document.RootElement;
        var children = "attributes";
        foreach (var name in path.Split('.'))
        {
            descriptor = Assert.Single(
                descriptor
                    .GetProperty(children)
                    .EnumerateArray(),
                child => child
                    .GetProperty("name")
                    .ValueEquals(name));

            children = "subAttributes";
        }

        Assert.Equal(
            type,
            descriptor
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            mutability,
            descriptor
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            descriptor
                .GetProperty("returned")
                .GetString());

        // WHY: RFC 7643 section 2.3 gives complex attributes no uniqueness, so their descriptor omits it.
        Assert.Equal(
            uniqueness,
            descriptor.TryGetProperty("uniqueness", out var published)
                ? published.GetString()
                : null);

        Assert.Equal(
            multiValued,
            descriptor
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            required,
            descriptor
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            caseExact,
            descriptor.TryGetProperty("caseExact", out var exact)
                ? exact.GetBoolean()
                : null);

        Assert.Equal(
            path switch
            {
                "groups.$ref" => ["Group"],
                _ => [],
            },
            Strings(descriptor, "referenceTypes"));

        Assert.Equal(
            path switch
            {
                "groups.type" => ["direct", "indirect"],
                _ => [],
            },
            Strings(descriptor, "canonicalValues"));
    }

    private static string?[] Strings(
        JsonElement descriptor,
        string name
    ) => descriptor.TryGetProperty(name, out var values)
        ? values
            .EnumerateArray()
            .Select(value => value.GetString())

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];
}
