namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string EmptySeals = """{"schemas":["urn:example:asset"],"seals":[]}""";

    private const string EmptySerials = """{"schemas":["urn:example:stamp"],"serials":[]}""";

    private const string ProviderSeal =
        """{"schemas":["urn:example:stamp"],"seals":[{"value":"A","issuer":"provider"}]}""";

    private const string RepeatOldLabel = """{"op":"replace","path":"routes[label pr]","value":{"label":"old"}}""";

    private static readonly ScimResourceTypeDefinition s_registered = new(
        "Stamp",
        "/Stamps",
        new ScimSchemaDefinition(
            "urn:example:stamp",
            "Stamp",
            [
                new ScimAttributeDefinition(
                    "serials",
                    ScimAttributeType.Text,
                    multiValued: true,
                    mutability: ScimMutability.Immutable),
                new ScimAttributeDefinition(
                    "seals",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    mutability: ScimMutability.Immutable,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "issuer",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                    ]),
            ]));

    private static readonly ScimResourceTypeDefinition s_requiredIssuerSeals = new(
        "Asset",
        "/Assets",
        new ScimSchemaDefinition(
            "urn:example:asset",
            "Asset",
            [
                new ScimAttributeDefinition(
                    "seals",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    mutability: ScimMutability.Immutable,
                    subAttributes: [new ScimAttributeDefinition("issuer", ScimAttributeType.Text, required: true)]),
            ]));

    private static readonly ScimResourceTypeDefinition s_immutableRoutes = new(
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
                    mutability: ScimMutability.Immutable,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true),
                    ]),
            ]));

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_UnfilteredChildOfAnEmptyImmutableList_CreatesOneEntry(
        string action
    )
    {
        // Arrange
        var operation = $$"""{"op":"{{action}}","path":"seals.issuer","value":"first"}""";

        // Act
        var first = Apply(EmptySeals, s_requiredIssuerSeals, operation);

        // Assert
        Assert.Equal(
            "first",
            Assert
                .Single(
                    first
                        .Resource
                        .GetProperty("seals")
                        .EnumerateArray())
                .GetProperty("issuer")
                .GetString());
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_UnfilteredChildOfAnAssignedImmutableList_ThrowsMutability(
        string action
    )
    {
        // Arrange
        var first = Apply(
            EmptySeals,
            s_requiredIssuerSeals,
            $$"""{"op":"{{action}}","path":"seals.issuer","value":"first"}""");

        var assigned = first.Resource.GetRawText();

        // Act
        var error = Record.Exception(() => Apply(
            assigned,
            s_requiredIssuerSeals,
            """{"op":"replace","path":"seals.issuer","value":"second"}"""));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", denied.ScimType);
    }

    [Theory]
    [InlineData("""{"schemas":["urn:example:asset"],"routes":[{"label":"old","tags":[]}]}""")]
    [InlineData("""{"schemas":["urn:example:asset"],"routes":[{"label":"old"}]}""")]
    public void Apply_RepeatedImmutableRecordWithAnEmptyOrAbsentChildList_ReportsNoChange(
        string current
    )
    {
        // Act
        var result = Apply(current, s_immutableRoutes, RepeatOldLabel);

        // Assert
        Assert.False(result.Changed);
    }

    [Fact]
    public void Apply_RepeatedImmutableRecordOmittingAnAssignedChildList_ThrowsMutability()
    {
        // Arrange
        const string current = """{"schemas":["urn:example:asset"],"routes":[{"label":"old","tags":["assigned"]}]}""";

        // Act
        var error = Record.Exception(() => Apply(current, s_immutableRoutes, RepeatOldLabel));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", denied.ScimType);
    }

    [Fact]
    public void Apply_FirstAssignmentOfAnImmutableChild_StoresTheValue()
    {
        // Arrange
        const string operation = """{"op":"add","path":"members[value eq \"B\"].display","value":"First"}""";

        // Act
        var result = Apply(Group, ScimIdentityResourceTypes.Group, operation);

        // Assert
        Assert.Equal(
            "First",
            result
                .Resource
                .GetProperty("members")[1]
                .GetProperty("display")
                .GetString());
    }

    [Fact]
    public void Apply_ChangeOfAnAssignedImmutableChild_ThrowsMutability()
    {
        // Arrange
        var result = Apply(
            Group,
            ScimIdentityResourceTypes.Group,
            """{"op":"add","path":"members[value eq \"B\"].display","value":"First"}""");

        var assigned = result.Resource.GetRawText();

        // Act
        var error = Record.Exception(() => Apply(
            assigned,
            ScimIdentityResourceTypes.Group,
            """{"op":"replace","path":"members[value eq \"B\"].display","value":"Second"}"""));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void Apply_InitialValuesForAnEmptyImmutableList_StoresTheValues(
        string operation
    )
    {
        // Arrange
        var patch = $$"""{"op":"{{operation}}","path":"serials","value":["A","B"]}""";

        // Act
        var result = Apply(EmptySerials, s_registered, patch);

        // Assert
        Assert.Equal(
            2,
            result
                .Resource
                .GetProperty("serials")
                .GetArrayLength());
    }

    [Fact]
    public void Apply_RemovalOfAnEmptyImmutableList_LeavesNoEntries()
    {
        // Arrange
        const string operation = """{"op":"remove","path":"serials"}""";

        // Act
        var result = Apply(EmptySerials, s_registered, operation);

        // Assert
        Assert.False(result.Resource.TryGetProperty("serials", out var value) && value.GetArrayLength() > 0);
    }

    [Fact]
    public void Apply_AddRepeatingASubsetOfAnImmutableList_ReportsNoChange()
    {
        // Arrange
        const string current = """{"schemas":["urn:example:stamp"],"serials":["A","B"]}""";

        // Act
        var result = Apply(current, s_registered, """{"op":"add","path":"serials","value":["B"]}""");

        // Assert
        Assert.False(result.Changed);
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"seals[value eq \"A\"]","value":{"value":"B"}}""")]
    [InlineData("""{"op":"replace","path":"seals","value":[{"value":"A","issuer":"provider"}]}""")]
    public void Apply_ChangeOfAnImmutableRecordOrItsReadOnlyChild_ThrowsMutability(
        string operation
    )
    {
        // Act
        var error = Record.Exception(() => Apply(ProviderSeal, s_registered, operation));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"seals[value eq \"A\"]","value":{"value":"A"}}""")]
    [InlineData("""{"op":"replace","path":"seals","value":[{"value":"A"}]}""")]
    [InlineData("""{"op":"add","path":"seals","value":[{"value":"A"}]}""")]
    public void Apply_RepeatedPublicChildOfAnImmutableRecord_RetainsTheServerChild(
        string operation
    )
    {
        // Act
        var result = Apply(ProviderSeal, s_registered, operation);

        // Assert
        Assert.False(result.Changed);
        Assert.Equal(
            "provider",
            result
                .Resource
                .GetProperty("seals")[0]
                .GetProperty("issuer")
                .GetString());
    }

    [Fact]
    public void Apply_EquivalentChildReplacementInAnImmutableRecord_RetainsTheOriginalSpelling()
    {
        // Arrange
        const string current = """{"schemas":["urn:example:stamp"],"seals":[{"value":"Alpha","issuer":"provider"}]}""";
        const string operation = """{"op":"replace","path":"seals[value eq \"Alpha\"].value","value":"alpha"}""";

        // Act
        var result = Apply(current, s_registered, operation);

        // Assert
        Assert.False(result.Changed);
        Assert.Equal(
            "Alpha",
            result
                .Resource
                .GetProperty("seals")[0]
                .GetProperty("value")
                .GetString());
    }
}
