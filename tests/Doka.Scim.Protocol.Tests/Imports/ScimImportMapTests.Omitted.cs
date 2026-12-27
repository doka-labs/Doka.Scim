using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Importing;

public sealed partial class ScimImportMapTests
{
    [Theory]
    [InlineData("Caf\u00e9", "Cafe\u0301", 0)]
    [InlineData("Caf\u00e9", "CAFE\u0301", 0)]
    [InlineData("Caf\u00e9", "Cafe", 1)]
    public void Omitted_RecordWithAnotherSpellingOfTheOwnTypeValue_ListsOnlyAnotherTypeValue(
        string own,
        string sent,
        int omitted
    )
    {
        // Arrange
        Assert.True(ScimIdentitySchemas.User.TryGetAttribute("emails", out var emails));
        var map = new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [new ScimImportField(["mails"], UserPath("emails"))]);

        var record = Row($$"""{"mails":[{"type":"{{sent}}","value":"a@example.com"}]}""");
        var field = new ScimChannelField(
            ScimIdentitySchemas.User.Id,
            ScimChannelElements.FieldPath(emails, ScimChannelElements.Key(emails, own)));

        // Act
        var fields = map.Omitted(record, [field]);

        // Assert
        Assert.Equal(omitted, fields.Count);
    }
}
