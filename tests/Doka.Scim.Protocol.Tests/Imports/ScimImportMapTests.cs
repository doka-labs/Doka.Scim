using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Importing;

namespace Doka.Scim.Protocol.Tests.Importing;

public sealed partial class ScimImportMapTests
{
    private const string EmojiAndReplacementCharacterRow = """{"\uD83D\uDE00":"anna","\uFFFD":"4711"}""";

    private const string AccountsAndLabels = """{"accounts":[{"login":"anna"}],"labels":{"0":"Anna"}}""";

    private static readonly string[] s_rows = ["first", "second"];

    [Fact]
    public void CreateResource_SupplementaryCharacterSourcePath_ReadsTheEscapedMember()
    {
        // Arrange
        var mapping = EmojiLoginMap();
        var row = Row(EmojiAndReplacementCharacterRow);

        // Act
        var result = Create(mapping, row);

        // Assert
        Assert.Equal(
            "anna",
            result
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public void CreateResource_NestedCoreAndExtensionSourcePaths_BindsTheTypedFields()
    {
        // Arrange
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var map = CoreAndExtensionMap();
        var record = Row("""{"account":{"login":"anna"},"first":"Anna","cc":"001"}""");

        // Act
        var resource = Create(map, record);

        // Assert
        Assert.Equal(
            "anna",
            resource
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "Anna",
            resource
                .GetProperty("name")
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "001",
            resource
                .GetProperty(enterprise)
                .GetProperty("costCenter")
                .GetString());

        Assert.Equal(
            2,
            resource
                .GetProperty("schemas")
                .GetArrayLength());
    }

    [Fact]
    public void CreateResource_NumericSegmentUnderAnArrayAndUnderAnObject_ReadsTheItemAndTheMember()
    {
        // Arrange
        var map = new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [
                new ScimImportField(["accounts", "0", "login"], UserPath("userName")),
                new ScimImportField(["labels", "0"], UserPath("displayName")),
            ]);

        var record = Row(AccountsAndLabels);

        // Act
        var result = Create(map, record);

        // Assert
        Assert.Equal(
            "anna",
            result
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "Anna",
            result
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public void CreateResource_ConverterReturningDuplicateMembers_ThrowsBadRequest()
    {
        // Arrange
        using var document = JsonDocument.Parse("""{"givenName":"Anna","givenName":"Anna"}""");
        var duplicate = document.RootElement.Clone();
        var map = new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [
                new ScimImportField(["login"], UserPath("userName")),
                new ScimImportField(["first"], UserPath("name"), _ => duplicate),
            ]);

        // Act
        var error = Record.Exception(() => map.CreateResource(
            JsonSerializer.SerializeToElement(
                new
                {
                    login = "anna",
                    first = "Anna",
                }),
            false));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    private static JsonElement Row(
        string json
    ) => Assert.Single(ScimSourceRow.ReadJsonArray(Encoding.UTF8.GetBytes("[" + json + "]")))
        .Fields;

    private static JsonElement Create(
        ScimImportMap map,
        JsonElement record
    ) => JsonSerializer.SerializeToElement(map.CreateResource(record, false));

    private static ScimFilterPath UserPath(
        string attribute,
        string? subAttribute = null
    ) => new(null, attribute, subAttribute);

    private static ScimImportMap EmojiLoginMap() => new(
        ScimIdentityResourceTypes.User,
        [new ScimImportField(["\U0001F600"], UserPath("userName"))]);

    private static ScimImportMap CoreAndExtensionMap() => new(
        ScimIdentityResourceTypes.User,
        [
            new ScimImportField(["account", "login"], UserPath("userName")),
            new ScimImportField(["first"], UserPath("name", "givenName")),
            new ScimImportField(["cc"], new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "costCenter", null)),
        ]);
}
