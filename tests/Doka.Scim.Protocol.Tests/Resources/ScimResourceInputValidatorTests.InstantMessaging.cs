using System.Text;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    private const string ImsUser =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada","ims":["""
        + """{"value":" Ada.L @Chat.Example\t","type":"xmpp"}]}""";

    [Fact]
    public void Parse_InstantMessagingAddressWithWhitespaceAndCapitals_StoresItWithoutWhitespaceInLowerCase()
    {
        // Act
        var input = ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(ImsUser), ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            "ada.l@chat.example",
            input
                .WritableAttributes
                .GetProperty("ims")[0]
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public void Parse_InstantMessagingAddressOnAConnectionThatKeepsValues_StoresItAsSent()
    {
        // Act
        var input = ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes(ImsUser),
            ScimIdentityResourceTypes.User,
            64,
            null,
            canonicalValues: false);

        // Assert
        Assert.Equal(
            " Ada.L @Chat.Example\t",
            input
                .WritableAttributes
                .GetProperty("ims")[0]
                .GetProperty("value")
                .GetString());
    }
}
