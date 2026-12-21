using Doka.Scim.Protocol.Search;

namespace Doka.Scim.Protocol.Tests.Search;

public sealed partial class ScimSearchRequestTests
{
    [Theory]
    [InlineData("attributes", false)]
    [InlineData("attributes", true)]
    [InlineData("excludedAttributes", false)]
    [InlineData("excludedAttributes", true)]
    public void Parse_ProjectionField_ReturnsTheRequestedPath(
        string field,
        bool fromBody
    )
    {
        // Act
        var request = ParseProjection(field, fromBody, "displayName");

        // Assert
        var selection = Selection(request, field);
        Assert.NotNull(selection);
        Assert.Equal("displayName", Assert.Single(selection));
    }

    [Theory]
    [InlineData("attributes", false)]
    [InlineData("attributes", true)]
    [InlineData("excludedAttributes", false)]
    [InlineData("excludedAttributes", true)]
    public void Parse_ProjectionField_ReturnsSelectionThatRejectsReplacingAPath(
        string field,
        bool fromBody
    )
    {
        // Arrange
        var request = ParseProjection(field, fromBody, "displayName");
        var list = (IList<string>)Assert.IsType<IReadOnlyList<string>>(Selection(request, field), exactMatch: false);

        // Act
        var error = Record.Exception(() => list[0] = "userName");

        // Assert
        Assert.IsType<NotSupportedException>(error);
    }

    [Theory]
    [InlineData("attributes", false)]
    [InlineData("attributes", true)]
    [InlineData("excludedAttributes", false)]
    [InlineData("excludedAttributes", true)]
    public void Parse_OtherProjectionPath_ChangesTheContinuationFingerprint(
        string field,
        bool fromBody
    )
    {
        // Act
        var request = ParseProjection(field, fromBody, "displayName");
        var other = ParseProjection(field, fromBody, "userName");

        // Assert
        Assert.NotEqual(other.ContinuationFingerprint, request.ContinuationFingerprint);
    }

    [Theory]
    [InlineData("attributes")]
    [InlineData("excludedAttributes")]
    public void Parse_BodyProjectionDroppingAUrlPathUnderBodyPrecedence_ThrowsBadRequestWithoutScimType(
        string field
    )
    {
        // Arrange
        var options = new ScimSearchOptions
        {
            BodyPrecedenceFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { field },
        };

        var query = new[] { KeyValuePair.Create(field, "userName,displayName") };
        var body = ProjectionBody(field, ["userName"]);

        // Act
        var error = Record.Exception(() => ScimSearchRequest.Parse(query, body, options));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, protocolError.Status);
        Assert.Null(protocolError.ScimType);
    }

    [Theory]
    [InlineData("attributes")]
    [InlineData("excludedAttributes")]
    public void Parse_BodyProjectionReorderingTheUrlPathsUnderBodyPrecedence_ReturnsTheBodyOrder(
        string field
    )
    {
        // Arrange
        var options = new ScimSearchOptions
        {
            BodyPrecedenceFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { field },
        };

        var query = new[] { KeyValuePair.Create(field, "userName,displayName") };
        var body = ProjectionBody(field, ["displayName", "userName"]);

        // Act
        var result = ScimSearchRequest.Parse(query, body, options);

        // Assert
        Assert.Equal(["displayName", "userName"], result.Attributes ?? result.ExcludedAttributes);
    }

    private static ScimSearchRequest ParseProjection(
        string field,
        bool fromBody,
        string path
    ) => fromBody
        ? ScimSearchRequest.Parse([], ProjectionBody(field, [path]))
        : Query((field, path));

    private static IReadOnlyList<string>? Selection(
        ScimSearchRequest request,
        string field
    ) => field == "attributes"
        ? request.Attributes
        : request.ExcludedAttributes;
}
