using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    private static readonly ScimResourceTypeDefinition s_multiValuedRoutes = new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:Entry",
            "Entry",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition("value", ScimAttributeType.Text, multiValued: true),
                    ]),
            ]));

    private static readonly ScimResourceTypeDefinition s_wholeNumberSamples = new(
        "Metric",
        "/Metrics",
        new ScimSchemaDefinition(
            "urn:example:Metric",
            "Metric",
            [
                new ScimAttributeDefinition(
                    "samples",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text),
                        new ScimAttributeDefinition("value", ScimAttributeType.WholeNumber),
                    ]),
            ]));

    [Theory]
    [InlineData(ScimMutability.ReadWrite)]
    [InlineData(ScimMutability.WriteOnly)]
    public void Parse_OnePrivatePrimaryInASubmittedList_SegregatesEveryPrimaryFlag(
        ScimMutability mutability
    )
    {
        // Arrange
        var type = PrivatePrimaryRoutes(mutability);

        // Act
        var valid = SubmitRoutes(type, false);

        // Assert
        var flags = valid.GetWriteOnlyValues();
        Assert.Equal(["/routes/0/Primary", "/routes/1/Primary"], flags.Select(flag => flag.Path));
        Assert.All(
            valid
                .WritableAttributes
                .GetProperty("routes")
                .EnumerateArray(),
            entry => Assert.False(entry.TryGetProperty("Primary", out _)));
    }

    [Theory]
    [InlineData(ScimMutability.ReadWrite)]
    [InlineData(ScimMutability.WriteOnly)]
    public void Parse_TwoPrivatePrimariesInASubmittedList_ThrowsInvalidValue(
        ScimMutability mutability
    )
    {
        // Arrange
        var type = PrivatePrimaryRoutes(mutability);

        // Act
        var failure = Record.Exception(() => SubmitRoutes(type, true));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidValue", error.ScimType);
    }

    [Theory]
    [InlineData("""["North","West"]""", """["south","west"]""")]
    [InlineData("""[]""", """[""]""")]
    public void Parse_EntriesDifferingInTheDeclaredMultiValuedComponent_KeepsBothEntries(
        string first,
        string second
    )
    {
        // Arrange
        var body = TwoWorkRoutes(first, second);

        // Act
        var input = ScimResourceInputValidator.Parse(body, s_multiValuedRoutes);

        // Assert
        Assert.Equal(
            2,
            input
                .WritableAttributes
                .GetProperty("routes")
                .GetArrayLength());
    }

    [Theory]
    [InlineData("""["North","West"]""", """["north","WEST"]""")]
    [InlineData("""[]""", """null""")]
    public void Parse_EntriesEqualInTheDeclaredMultiValuedComponent_ThrowsInvalidValue(
        string first,
        string second
    )
    {
        // Arrange
        var body = TwoWorkRoutes(first, second);

        // Act
        var failure = Record.Exception(() => ScimResourceInputValidator.Parse(body, s_multiValuedRoutes));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidValue", error.ScimType);
    }

    [Theory]
    [InlineData("""[{"value":"Sales@example.org","type":"work"},{"TYPE":"on-call","VALUE":"Sales@example.org"}]""")]
    [InlineData("""[{"type":"work"},{"value":"","type":"work"}]""")]
    public void Parse_EmailsDifferingInTypeOrValue_KeepsBothEntriesRegardlessOfMemberOrder(
        string emails
    )
    {
        // Arrange
        var body = PersonWithEmails(emails);

        // Act
        var list = ScimResourceInputValidator
            .Parse(body, ScimIdentityResourceTypes.User)
            .WritableAttributes
            .GetProperty("emails");

        // Assert
        Assert.Equal(2, list.GetArrayLength());
        Assert.All(
            SuppliedMembers(emails),
            member => Assert.Equal(
                member.Value,
                list[member.Index]
                    .GetProperty(member.Name.ToLowerInvariant())
                    .GetString()));
    }

    [Theory]
    [InlineData("""[{"value":"Stra\u00dfe","type":"home"},{"TYPE":"HOME","VALUE":"STRASSE"}]""")]
    [InlineData("""[{"type":"work"},{"value":null,"type":"WORK"}]""")]
    public void Parse_EmailsEqualInTypeAndValue_ThrowsInvalidValue(
        string emails
    )
    {
        // Arrange
        var body = PersonWithEmails(emails);

        // Act
        var failure = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidValue", error.ScimType);
    }

    [Theory]
    [InlineData(ScimAttributeType.Text, "\"Ab\"", "\"ab\"")]
    [InlineData(ScimAttributeType.FractionalNumber, "1.00", "1.01")]
    [InlineData(ScimAttributeType.Boolean, "false", "true")]
    [InlineData(ScimAttributeType.DateTime, "\"2020-01-01T00:00:00\"", "\"2020-01-01T00:00:00Z\"")]
    public void Parse_SamplesDifferingUnderTheDeclaredComponentEquality_KeepsBothSamples(
        ScimAttributeType kind,
        string first,
        string second
    )
    {
        // Arrange
        var type = SamplesOf(kind);
        var body = TwoReadings(first, second);

        // Act
        var input = ScimResourceInputValidator.Parse(body, type);

        // Assert
        Assert.Equal(
            2,
            input
                .WritableAttributes
                .GetProperty("samples")
                .GetArrayLength());
    }

    [Theory]
    [InlineData(ScimAttributeType.Text, "\"Ab\"", "\"Ab\"")]
    [InlineData(ScimAttributeType.FractionalNumber, "1.00", "0.10E1")]
    [InlineData(ScimAttributeType.WholeNumber, "-0", "0")]
    [InlineData(ScimAttributeType.DateTime, "\"2020-01-01T04:00:00+04:00\"", "\"2020-01-01T00:00:00Z\"")]
    [InlineData(ScimAttributeType.Binary, "\"YQ==\"", "\"YR==\"")]
    public void Parse_SamplesEqualUnderTheDeclaredComponentEquality_ThrowsInvalidValue(
        ScimAttributeType kind,
        string first,
        string second
    )
    {
        // Arrange
        var type = SamplesOf(kind);
        var body = TwoReadings(first, second);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, type));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Fact]
    public void Parse_NumericListsOfGrowingSize_AllocatesInProportionToTheNumberOfEntries()
    {
        // Act
        var warmUp = Measure(16);
        var small = Measure(128);
        var large = Measure(512);

        // Assert
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Allocated bytes for 128 and 512 entries: {small.Bytes} and {large.Bytes}.");

        Assert.Equal(16, warmUp.Entries);
        Assert.Equal(128, small.Entries);
        Assert.Equal(512, large.Entries);
        Assert.True(
            large.Bytes < 8 * small.Bytes,
            $"Allocated bytes for 128 and 512 entries: {small.Bytes} and {large.Bytes}.");
    }

    private static ScimResourceTypeDefinition PrivatePrimaryRoutes(
        ScimMutability mutability
    ) => new(
        "Entry",
        "/Entries",
        new ScimSchemaDefinition(
            "urn:example:Entry",
            "Entry",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "Primary",
                            ScimAttributeType.Boolean,
                            mutability: mutability,
                            returned: ScimReturned.Never),
                    ]),
            ]));

    private static ScimResourceInput SubmitRoutes(
        ScimResourceTypeDefinition type,
        bool second
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = s_schemaIds,
                routes = new[]
                {
                    new
                    {
                        label = "east",
                        PRIMARY = true,
                    },
                    new
                    {
                        label = "west",
                        PRIMARY = second,
                    },
                },
            }),
        type);

    private static byte[] TwoWorkRoutes(
        string first,
        string second
    ) => Encoding.UTF8.GetBytes(
        $$"""
        {"schemas":["urn:example:Entry"],"routes":[{"type":"work","value":{{first}}},{"type":"work",
        "value":{{second}}}]}
        """);

    private static byte[] PersonWithEmails(
        string emails
    ) => Encoding.UTF8.GetBytes(
        $$"""{"schemas":["{{ScimIdentitySchemas.User.Id}}"],"userName":"person","emails":{{emails}}}""");

    private static List<(int Index, string Name, string? Value)> SuppliedMembers(
        string emails
    )
    {
        using var supplied = JsonDocument.Parse(emails);

        return supplied
            .RootElement
            .EnumerateArray()
            .SelectMany((entry, index) => entry
                .EnumerateObject()
                .Select(member => (index, member.Name, member.Value.GetString())))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();
    }

    private static ScimResourceTypeDefinition SamplesOf(
        ScimAttributeType kind
    ) => new(
        "Metric",
        "/Metrics",
        new ScimSchemaDefinition(
            "urn:example:Metric",
            "Metric",
            [
                new ScimAttributeDefinition(
                    "samples",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("type", ScimAttributeType.Text), new ScimAttributeDefinition(
                            "value",
                            kind,
                            caseExact: kind == ScimAttributeType.Text
                                ? true
                                : null),
                    ]),
            ]));

    private static byte[] TwoReadings(
        string first,
        string second
    ) => Encoding.UTF8.GetBytes(
        $$"""{"schemas":["urn:example:Metric"],"samples":[{"value":{{first}},"type":"reading"},"""
        + $$"""{"type":"READING","value":{{second}}}]}""");

    private static (long Bytes, int Entries) Measure(
        int count
    )
    {
        var input = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { s_wholeNumberSamples.BaseSchema.Id },
                samples = Enumerable
                    .Range(0, count)
                    .Select(value => new
                    {
                        type = "reading",
                        value,
                    }),
            });

        var start = GC.GetAllocatedBytesForCurrentThread();
        var resource = ScimResourceInputValidator.Parse(input, s_wholeNumberSamples);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        return (bytes, resource
            .WritableAttributes
            .GetProperty("samples")
            .GetArrayLength());
    }
}
