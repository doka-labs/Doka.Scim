namespace Doka.EntityFrameworkCore.Scim.Tests.Journal;

public sealed class ScimJournalTests
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "feed", "auditor");
    private static readonly ScimResourceTypeDefinition s_type = ScimIdentityResourceTypes.User;

    [Theory]
    [InlineData("""[{"value":"a","type":"home"}]""", """[{"value":"a","type":"work"}]""", false)]
    [InlineData("""[{"value":"a"},{}]""", """[{},{"value":"a"}]""", true)]
    [InlineData("""[{"value":"a"},{}]""", """[{"value":"a"},{"value":null}]""", false)]
    [InlineData("""[{}]""", """[{"value":null}]""", true)]
    public void Read_MultivaluedChildrenChangedInPosition_ReportsValuePathOnlyForPositionalValueChanges(
        string before,
        string after,
        bool valueChanged
    )
    {
        // Arrange
        using var prior = JsonDocument.Parse("{\"emails\":" + before + "}");
        using var next = JsonDocument.Parse("{\"emails\":" + after + "}");

        // Act
        var capture = ScimJournalCapture.Read(
            s_scope,
            s_type,
            new ScimJournalPolicy(),
            prior.RootElement,
            next.RootElement,
            []);

        // Assert
        var paths = capture.Paths.Split(' ');
        Assert.Contains("emails", paths);
        Assert.Equal(valueChanged, paths.Contains("emails.value", StringComparer.Ordinal));
        Assert.Null(capture.Values);
    }
}
