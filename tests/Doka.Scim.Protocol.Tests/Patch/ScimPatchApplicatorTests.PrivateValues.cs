using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string TwoRoutes = """{"schemas":["urn:example:asset"],"routes":[{"value":"old"},{"value":"new"}]}""";

    private const string PromoteNewRoute =
        """{"op":"replace","path":"routes[value eq \"new\"].primary","value":true}""";

    private static readonly ScimResourceTypeDefinition s_protectedPrimary = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "routes",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition("primary", ScimAttributeType.Boolean, returned: ScimReturned.Never),
                    ]),
            ]));

    [Fact]
    public void ApplyWithProtectedPrimary_PreviousPrimaryUnavailable_ThrowsServiceUnavailable()
    {
        // Arrange
        var resource = Element(TwoRoutes);
        var operations = Parse(s_protectedPrimary, PromoteNewRoute);
        var previous = new PreviousPrimary(null);

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.ApplyWithProtectedPrimary(
            resource,
            s_protectedPrimary,
            operations,
            new ScimFilterEvaluator(),
            previous.Read));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, rejection.Status);
        Assert.Equal(["/routes/0/primary"], previous.Pointers.Distinct());
    }

    [Fact]
    public void ApplyWithProtectedPrimary_PreviousPrimarySet_ResetsItAndSetsTheNewPrimary()
    {
        // Arrange
        var resource = Element(TwoRoutes);
        var operations = Parse(s_protectedPrimary, PromoteNewRoute);
        var previous = new PreviousPrimary(true);

        // Act
        var result = ScimPatchApplicator.ApplyWithProtectedPrimary(
            resource,
            s_protectedPrimary,
            operations,
            new ScimFilterEvaluator(),
            previous.Read);

        // Assert
        Assert.Equal(["/routes/0/primary"], previous.Pointers.Distinct());
        Assert.True(JsonElement.DeepEquals(resource, result.Resource));
        var fields = result.GetWriteOnlyValues();
        Assert.Equal(2, fields.Length);
        Assert.True(
            fields
                .Single(field => field.Path == "/routes/1/primary")
                .GetValue()
                .GetBoolean());

        Assert.False(
            fields
                .Single(field => field.Path == "/routes/0/primary")
                .GetValue()
                .GetBoolean());
    }

    [Fact]
    public void ApplyWithProtectedPrimary_PreviousPrimaryNotSet_SetsOnlyTheNewPrimary()
    {
        // Arrange
        var resource = Element(TwoRoutes);
        var operations = Parse(s_protectedPrimary, PromoteNewRoute);
        var previous = new PreviousPrimary(false);

        // Act
        var result = ScimPatchApplicator.ApplyWithProtectedPrimary(
            resource,
            s_protectedPrimary,
            operations,
            new ScimFilterEvaluator(),
            previous.Read);

        // Assert
        Assert.Equal(["/routes/0/primary"], previous.Pointers.Distinct());
        Assert.True(JsonElement.DeepEquals(resource, result.Resource));
        var fields = result.GetWriteOnlyValues();
        Assert.Single(fields);
        Assert.True(
            fields
                .Single(field => field.Path == "/routes/1/primary")
                .GetValue()
                .GetBoolean());
    }

    [Fact]
    public void Apply_ReplacementOfAnAssignedImmutableOwnerWithAPrivateChild_ForwardsOnlyThePrivateChild()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
            "Bound",
            "/Bound",
            new ScimSchemaDefinition(
                "urn:example:bound",
                "Bound",
                [
                    new ScimAttributeDefinition(
                        "seal",
                        ScimAttributeType.Complex,
                        mutability: ScimMutability.Immutable,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "secret",
                                ScimAttributeType.Text,
                                mutability: ScimMutability.WriteOnly),
                        ]),
                ]));

        var stored = Element("""{"schemas":["urn:example:bound"],"seal":{"label":"A"}}""");
        var operations = Parse(type, """{"op":"replace","path":"seal","value":{"label":"A","secret":"synthetic"}}""");

        // Act
        var result = ScimPatchApplicator.Apply(
            stored,
            type,
            operations,
            new ScimFilterEvaluator(),
            path => path == "/seal/secret");

        // Assert
        Assert.Equal(
            "/seal/secret",
            Assert.Single(result.GetWriteOnlyValues())
                .Path);

        Assert.False(
            result
                .Resource
                .GetProperty("seal")
                .TryGetProperty("secret", out _));
    }

    private sealed class PreviousPrimary
    {
        private readonly bool? _value;

        public PreviousPrimary(
            bool? value
        )
        {
            _value = value;
        }

        public List<string> Pointers { get; } = [];

        public bool? Read(
            string pointer
        )
        {
            Pointers.Add(pointer);
            return _value;
        }
    }
}
