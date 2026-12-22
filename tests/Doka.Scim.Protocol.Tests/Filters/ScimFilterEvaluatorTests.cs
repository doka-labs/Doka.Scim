using System.Text.Json;
using Doka.Scim.Protocol.Filters;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed partial class ScimFilterEvaluatorTests
{
    private const string TwoEmails =
        """{"emails":[{"type":"work","value":"a.example"},{"type":"home","value":"b.org"}]}""";

    private const string StaffSchema = "urn:example:staff";

    private const string UserNameInBothSchemas =
        """{"userName":"Stra\u00dfe","urn:example:staff":{"userName":"Stra\u00dfe"}}""";

    private const string BinaryItems = """["AQ==","AQ","Ag=="]""";

    private static readonly ScimResourceTypeDefinition s_type = new(
        "Measurement",
        "/Measurements",
        new ScimSchemaDefinition(
            "urn:example:measure",
            "Measurement",
            [
                new ScimAttributeDefinition("quantity", ScimAttributeType.FractionalNumber),
                new ScimAttributeDefinition("numeral", ScimAttributeType.WholeNumber),
                new ScimAttributeDefinition("bytes", ScimAttributeType.Binary, multiValued: true),
                new ScimAttributeDefinition("when", ScimAttributeType.DateTime),
                new ScimAttributeDefinition("active", ScimAttributeType.Boolean),
                new ScimAttributeDefinition("text", ScimAttributeType.Text),
                new ScimAttributeDefinition("exact", ScimAttributeType.Text, caseExact: true),
            ]));

    private static readonly ScimAttributeDefinition s_tokens = new(
        "tokens",
        ScimAttributeType.Binary,
        multiValued: true);

    public static TheoryData<string, string> CaseExactTextOrderedAfterTheLiteralCases => new()
    {
        { "exact gt \"a\"", """{"exact":"z"}""" },
        { $"exact gt \"e{(char)0x0301}\"", """{"exact":"\u00e9"}""" },
    };

    [Theory]
    [InlineData("emails[type eq \"work\"] and emails[value ew \".org\"]")]
    [InlineData("emails.type eq \"work\" and emails.value ew \".org\"")]
    [InlineData("emails[type eq \"work\" or type eq \"other\" and value ew \".org\"]")]
    [InlineData("emails co \".org\"")]
    [InlineData("emails.type ne \"home\"")]
    public void Bind_ValuePathConditionsMetAsTheFilterGroupsThem_Matches(
        string filter
    )
    {
        // Act
        var matched = Evaluate(filter, TwoEmails, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(matched);
    }

    [Theory]
    [InlineData("emails[type eq \"work\" and value ew \".org\"]")]
    [InlineData("emails[type eq \"work\"] and not (emails[type eq \"home\" and value ew \".org\"])")]
    [InlineData("emails[(type eq \"work\" or type eq \"other\") and value ew \".org\"]")]
    [InlineData("not (emails.type eq \"home\")")]
    public void Bind_ValuePathConditionsNotMetByOneElement_DoesNotMatch(
        string filter
    )
    {
        // Act
        var matched = Evaluate(filter, TwoEmails, ScimIdentityResourceTypes.User);

        // Assert
        Assert.False(matched);
    }

    [Theory]
    [InlineData(
        "name[givenName eq \"Ada\" and familyName eq \"Lovelace\"]",
        """{"name":{"givenName":"Ada","familyName":"Lovelace"}}""")]
    [InlineData("name[not (givenName pr)]", """{"name":{"familyName":"Lovelace"}}""")]
    [InlineData("not (name[givenName pr])", "{}")]
    [InlineData("meta[resourceType eq \"User\"]", """{"meta":{"resourceType":"User"}}""")]
    public void Bind_ValuePathOverASingleComplexValue_Matches(
        string filter,
        string document
    )
    {
        // Act
        var matched = Evaluate(filter, document, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public void Bind_NegatedPresenceInsideAValuePathOverANullComplexValue_DoesNotMatch()
    {
        // Act
        var matched = Evaluate("name[not (givenName pr)]", """{"name":null}""", ScimIdentityResourceTypes.User);

        // Assert
        Assert.False(matched);
    }

    [Theory]
    [InlineData("quantity eq 1.0e100000000000000000000000", """{"quantity":10.0e99999999999999999999999}""")]
    [InlineData("quantity eq 1.0e-100000000000000000000000", """{"quantity":0.1e-99999999999999999999999}""")]
    [InlineData("quantity eq 0.000", """{"quantity":-0e999999999999999999999999}""")]
    [InlineData("quantity eq 120.000e0", """{"quantity":1.20e2}""")]
    [InlineData("quantity gt 1.0e999999999999999999999995", """{"quantity":10.00e999999999999999999999995}""")]
    [InlineData("numeral lt -99999999999999999999999999", """{"numeral":-100000000000000000000000000}""")]
    [InlineData("when gt \"2000-02-29T23:59:59.999999999Z\"", """{"when":"2000-03-01T01:00:00+01:00"}""")]
    [InlineData("when eq \"0000-03-01T00:00:00Z\"", """{"when":"0000-02-29T24:00:00-00:00"}""")]
    [InlineData("when lt \"2000-01-02T00:00:00Z\"", """{"when":"2000-01-01T00:00:00"}""")]
    [InlineData("when ne \"2000-01-01T12:00:00Z\"", """{"when":"2000-01-01T12:00:00"}""")]
    [InlineData("bytes eq \"AQI\"", """{"bytes":["AQI="]}""")]
    [InlineData("bytes sw \"AQ==\"", """{"bytes":["AQID"]}""")]
    [InlineData("bytes co \"\"", """{"bytes":[""]}""")]
    [InlineData("bytes eq null", """{"bytes":[]}""")]
    [InlineData("active pr", """{"active":false}""")]
    [InlineData("numeral pr", """{"numeral":0}""")]
    [InlineData("text eq \"\"", """{"text":""}""")]
    [InlineData("text eq \"STRASSE\"", """{"text":"Stra\u00dfe"}""")]
    [InlineData("text eq \"\u00e9\"", """{"text":"e\u0301"}""")]
    public void Bind_ComparisonTrueForTheLogicalValue_Matches(
        string filter,
        string json
    )
    {
        // Act
        var matched = Evaluate(filter, json, s_type);

        // Assert
        Assert.True(matched);
    }

    [Theory]
    [InlineData("when gt \"2000-01-01T00:00:00Z\"", """{"when":"2000-01-01T12:00:00"}""")]
    [InlineData("when eq \"2000-01-01T12:00:00Z\"", """{"when":"2000-01-01T12:00:00"}""")]
    [InlineData("bytes co \"AQI=\"", """{"bytes":["AQ==","Ag=="]}""")]
    [InlineData("bytes co \"AQ\"", """{"bytes":["AAQA"]}""")]
    [InlineData("bytes co \"\"", """{"bytes":[]}""")]
    [InlineData("text pr", """{"text":""}""")]
    [InlineData("text eq \"\"", """{"text":null}""")]
    [InlineData("exact eq \"\u00e9\"", """{"exact":"e\u0301"}""")]
    public void Bind_ComparisonFalseForTheLogicalValue_DoesNotMatch(
        string filter,
        string json
    )
    {
        // Act
        var matched = Evaluate(filter, json, s_type);

        // Assert
        Assert.False(matched);
    }

    [Theory]
    [InlineData("""{"named": [null, {"nested": "\u0000"}]}""")]
    [InlineData("""{"named": [null, {"nested": false}]}""")]
    [InlineData("""{"named": [null, {"nested": 0}]}""")]
    public void IsPresent_ValueTokenInsideADeeplyNestedDocument_ReturnsTrue(
        string json
    )
    {
        // Arrange
        using var document = DeeplyNested(json);

        // Act
        var present = ScimFilterEvaluator.IsPresent(document.RootElement);

        // Assert
        Assert.True(present);
    }

    [Theory]
    [InlineData("""{"named": [null, {}, "", /* ignored */],}""")]
    public void IsPresent_OnlyNullEmptyObjectAndEmptyTextInsideADeeplyNestedDocument_ReturnsFalse(
        string json
    )
    {
        // Arrange
        using var document = DeeplyNested(json);

        // Act
        var present = ScimFilterEvaluator.IsPresent(document.RootElement);

        // Assert
        Assert.False(present);
    }

    [Fact]
    public void IsPresent_UndefinedElement_ReturnsFalse()
    {
        // Act
        var present = ScimFilterEvaluator.IsPresent(default);

        // Assert
        Assert.False(present);
    }

    [Theory]
    [InlineData("userName co \" \"", """{"userName":"John Smith"}""")]
    [InlineData("userName sw \"John \"", """{"userName":"John Smith"}""")]
    public void Bind_UserNameFragmentIncludingASpace_Matches(
        string filter,
        string json
    )
    {
        // Act
        var matched = Evaluate(filter, json, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(matched);
    }

    [Theory]
    [InlineData("userName eq \"STRASSE\"", """{"userName":"Stra\u00dfe"}""")]
    [InlineData("userName sw \"\u039f\u03a3\"", """{"userName":"\u039f\u03a3\u0391"}""")]
    public void Bind_UserNameDifferingOutsideThePrecisCaseMapping_DoesNotMatch(
        string filter,
        string json
    )
    {
        // Act
        var matched = Evaluate(filter, json, ScimIdentityResourceTypes.User);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void Bind_UserNameDefinitionReusedInAnExtensionSchema_MatchesByFullCaseFolding()
    {
        // Act
        var matched = Evaluate(StaffSchema + ":userName eq \"STRASSE\"", UserNameInBothSchemas, StaffUser());

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public void Bind_CoreUserNameNextToAnExtensionUserName_DoesNotMatchByFullCaseFolding()
    {
        // Act
        var matched = Evaluate("userName eq \"STRASSE\"", UserNameInBothSchemas, StaffUser());

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void BindSelector_PrimitiveBinaryElements_MatchesTheElementsWithTheSameDecodedBytes()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator();
        var tree = Parse("VaLuE eq \"AQ\"");
        using var items = JsonDocument.Parse(BinaryItems);

        // Act
        var match = evaluator.BindSelector(tree, s_tokens);

        // Assert
        Assert.Equal(
            [true, true, false],
            items
                .RootElement
                .EnumerateArray()
                .Select(match));
    }

    [Fact]
    public void AreEqual_BinaryValuesWithAndWithoutPadding_ReturnsTrue()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator();
        using var items = JsonDocument.Parse(BinaryItems);

        // Act
        var equal = evaluator.AreEqual(s_tokens, items.RootElement[0], items.RootElement[1]);

        // Assert
        Assert.True(equal);
    }

    [Fact]
    public void AreEqual_BinaryValuesWithDifferentBytes_ReturnsFalse()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator();
        using var items = JsonDocument.Parse(BinaryItems);

        // Act
        var equal = evaluator.AreEqual(s_tokens, items.RootElement[0], items.RootElement[2]);

        // Assert
        Assert.False(equal);
    }

    [Theory]
    [MemberData(nameof(CaseExactTextOrderedAfterTheLiteralCases))]
    public void Bind_CaseExactTextOrderedAfterTheLiteral_Matches(
        string filter,
        string json
    )
    {
        // Act
        var matched = Evaluate(filter, json, s_type);

        // Assert
        Assert.True(matched);
    }

    [Theory]
    [InlineData("exact gt \"B\"", """{"exact":"a"}""", ScimTextOrder.CodePoint)]
    [InlineData("exact lt \"B\"", """{"exact":"a"}""", ScimTextOrder.UnicodeCollation)]
    [InlineData("text lt \"B\"", """{"text":"a"}""", ScimTextOrder.CodePoint)]
    [InlineData("text lt \"B\"", """{"text":"a"}""", ScimTextOrder.UnicodeCollation)]
    public void Bind_RangeFilterInAConfiguredTextOrder_MatchesByThatOrderOnlyForCaseExactText(
        string filter,
        string json,
        ScimTextOrder order
    )
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator(textOrder: order);

        // Act
        var matched = Evaluate(filter, json, s_type, evaluator: evaluator);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public void Bind_CaseInsensitiveTextCanonicallyEquivalentToTheLiteral_DoesNotMatchGreaterThan()
    {
        // Act
        var matched = Evaluate($"text gt \"e{(char)0x0301}\"", """{"text":"\u00e9"}""", s_type);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void Bind_TenThousandDisjunctions_MatchesWithoutExhaustingTheCallStack()
    {
        // Arrange
        var filter = string.Join(" or ", Enumerable.Repeat("active pr", 10000));
        var tree = Parse(filter, new ScimFilterLimits(maximumConditions: 10000, maximumUtf8Bytes: 200000));
        using var resource = JsonDocument.Parse("""{"active":false}""");

        // Act
        var matches = new ScimFilterEvaluator().Bind(tree, s_type);
        var matched = matches(resource.RootElement);

        // Assert
        Assert.True(matched);
    }

    private static ScimResourceTypeDefinition StaffUser()
    {
        var userName = ScimIdentitySchemas.User.TryGetAttribute("userName", out var attribute)
            ? attribute
            : throw new InvalidOperationException("The User schema does not declare userName.");

        return new ScimResourceTypeDefinition(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [new ScimSchemaExtension(new ScimSchemaDefinition(StaffSchema, "Staff", [userName]), false)]);
    }

    private static JsonDocument DeeplyNested(
        string json
    ) => JsonDocument.Parse(
        new string('[', 80) + json + new string(']', 80),
        new JsonDocumentOptions
        {
            MaxDepth = 90,
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });

    private static ScimFilter Parse(
        string text,
        ScimFilterLimits? limits = null
    ) => ScimFilterParser.TryParse(text, out var filter, out _, limits)
        ? filter
        : throw new InvalidOperationException("The filter of the case does not parse.");

    private static bool Evaluate(
        string filter,
        string json,
        ScimResourceTypeDefinition type,
        bool multiType = false,
        ScimFilterEvaluator? evaluator = null
    )
    {
        var match = (evaluator ?? new ScimFilterEvaluator()).Bind(Parse(filter), type, multiType);
        using var document = JsonDocument.Parse(json);

        return match(document.RootElement);
    }
}
