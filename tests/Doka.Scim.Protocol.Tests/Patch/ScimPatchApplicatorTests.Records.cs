using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string ServerStampedRoute =
        """{"schemas":["urn:example:asset"],"routes":[{"label":"first","stamp":"server","serial":"fixed"}]}""";

    private const string ReplaceLabeledRoute =
        """{"op":"replace","path":"routes[label pr]","value":{"label":"second"}}""";

    private const string PrimaryChannels =
        """{"schemas":["urn:example:contact"],"channels":[{"value":"a","Primary":true},{"value":"b"}]}""";

    private static readonly ScimResourceTypeDefinition s_protectedRoutes = new(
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
                        new ScimAttributeDefinition("label", ScimAttributeType.Text, required: true),
                        new ScimAttributeDefinition(
                            "stamp",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                        new ScimAttributeDefinition(
                            "serial",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.Immutable),
                        new ScimAttributeDefinition("key", ScimAttributeType.Text, returned: ScimReturned.Never),
                    ]),
            ]));

    private static readonly ScimResourceTypeDefinition s_customPrimary = new(
        "Contact",
        "/Contacts",
        new ScimSchemaDefinition(
            "urn:example:contact",
            "Contact",
            [
                new ScimAttributeDefinition(
                    "channels",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition("Primary", ScimAttributeType.Boolean),
                    ]),
            ]));

    [Fact]
    public void Apply_ReplacementOfSelectedRecords_RemovesOmittedWritableChildrenOnEveryMatch()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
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
                            new ScimAttributeDefinition("kind", ScimAttributeType.Text),
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition("primary", ScimAttributeType.Boolean),
                        ]),
                ]));

        const string current =
            """{"schemas":["urn:example:asset"],"routes":[{"kind":"work","label":"one","primary":true},"""
            + """{"kind":"home","label":"untouched"},{"kind":"work","label":"two"}]}""";

        // Act
        var result = Apply(
            current,
            type,
            """{"op":"replace","path":"routes[kind eq \"work\"]","value":{"label":"replaced"}}""");

        // Assert
        var entries = result.Resource.GetProperty("routes");
        Assert.Equal(3, entries.GetArrayLength());
        Assert.Equal(
            "replaced",
            Assert
                .Single(
                    entries[0]
                        .EnumerateObject())
                .Value
                .GetString());

        Assert.Equal(
            "untouched",
            entries[1]
                .GetProperty("label")
                .GetString());

        Assert.True(JsonElement.DeepEquals(entries[0], entries[2]));
    }

    [Fact]
    public void Apply_SelectedRecordReplacementWithoutPermissionToClearAStoredSecret_ThrowsForbidden()
    {
        // Arrange
        var current = Element(ServerStampedRoute);
        var operations = Parse(s_protectedRoutes, ReplaceLabeledRoute);

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            current,
            s_protectedRoutes,
            operations,
            new ScimFilterEvaluator(),
            pointer => pointer == "/routes/0/key",
            canWritePrivateField: (_, path) => path != "routes.key"));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, rejection.Status);
    }

    [Fact]
    public void Apply_SelectedRecordReplacementWithPermission_PreservesServerFieldsAndClearsTheStoredSecret()
    {
        // Arrange
        var current = Element(ServerStampedRoute);
        var operations = Parse(s_protectedRoutes, ReplaceLabeledRoute);

        // Act
        var result = ScimPatchApplicator.Apply(
            current,
            s_protectedRoutes,
            operations,
            new ScimFilterEvaluator(),
            pointer => pointer == "/routes/0/key",
            canWritePrivateField: (_, _) => true);

        // Assert
        var item = Assert.Single(
            result
                .Resource
                .GetProperty("routes")
                .EnumerateArray());

        Assert.Equal(
            "server",
            item
                .GetProperty("stamp")
                .GetString());

        Assert.Equal(
            "fixed",
            item
                .GetProperty("serial")
                .GetString());

        Assert.Equal(
            "second",
            item
                .GetProperty("label")
                .GetString());

        var removed = Assert.Single(result.GetWriteOnlyValues());
        Assert.Equal("/routes/0/key", removed.Path);
        Assert.Equal(
            JsonValueKind.Null,
            removed.GetValue()
                .ValueKind);
    }

    [Fact]
    public void Apply_SelectedRecordReplacementOmittingARequiredChild_ThrowsMutability()
    {
        // Arrange
        var current = Element(ServerStampedRoute);
        var missing = Parse(s_protectedRoutes, """{"op":"replace","path":"routes[label pr]","value":{}}""");

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            current,
            s_protectedRoutes,
            missing,
            new ScimFilterEvaluator()));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Fact]
    public void Apply_PrimarySetOnASelectedEntry_ResetsOnlyTheFormerPrimary()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"emails[type eq \"home\"].primary","value":true}""";

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        var emails = result.Resource.GetProperty("emails");
        Assert.False(
            emails[0]
                .GetProperty("primary")
                .GetBoolean());

        Assert.True(
            emails[1]
                .GetProperty("primary")
                .GetBoolean());
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"channels[value eq \"b\"].PRIMARY","value":true}""")]
    [InlineData("""{"op":"replace","path":"channels[value eq \"b\"]","value":{"pRiMaRy":true}}""")]
    public void Apply_CustomPrimarySetOnAnExistingEntryInAnotherCase_UsesTheRegisteredFieldName(
        string operation
    )
    {
        // Act
        var result = Apply(PrimaryChannels, s_customPrimary, operation);

        // Assert
        var channels = result.Resource.GetProperty("channels");
        Assert.True(result.Changed);
        Assert.False(
            channels[0]
                .GetProperty("Primary")
                .GetBoolean());

        Assert.True(
            channels[channels.GetArrayLength() - 1]
                .GetProperty("Primary")
                .GetBoolean());

        Assert.All(channels.EnumerateArray(), entry => Assert.False(entry.TryGetProperty("primary", out _)));
    }

    [Fact]
    public void Apply_CustomPrimarySetOnAnAddedEntryInAnotherCase_UsesTheRegisteredFieldName()
    {
        // Arrange
        const string operation = """{"op":"add","path":"channels","value":[{"value":"c","pRiMaRy":true}]}""";

        // Act
        var result = Apply(PrimaryChannels, s_customPrimary, operation);

        // Assert
        var channels = result.Resource.GetProperty("channels");
        Assert.True(result.Changed);
        Assert.False(
            channels[0]
                .GetProperty("Primary")
                .GetBoolean());

        Assert.True(
            channels[channels.GetArrayLength() - 1]
                .GetProperty("Primary")
                .GetBoolean());

        Assert.All(channels.EnumerateArray(), entry => Assert.False(entry.TryGetProperty("primary", out _)));
        Assert.Equal(3, channels.GetArrayLength());
        Assert.False(
            channels[1]
                .TryGetProperty("Primary", out _));
    }

    [Fact]
    public void Apply_PrimarySetOnSeveralSelectedEntries_ThrowsInvalidValue()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"emails[value pr].primary","value":true}""";

        // Act
        var error = Record.Exception(() => Apply(User, ScimIdentityResourceTypes.User, operation));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }
}
