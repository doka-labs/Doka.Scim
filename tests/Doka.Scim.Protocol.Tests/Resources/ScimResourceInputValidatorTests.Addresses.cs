using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    private static readonly string[] s_userSchemas = ["urn:ietf:params:scim:schemas:core:2.0:User"];

    [Fact]
    public void Parse_AddressWithNewlinesInFormattedAndStreetAddress_KeepsThem()
    {
        // Arrange
        const string formatted = "100 Universal City Plaza\nHollywood, CA 91608 USA";
        const string street = "100 Universal City Plaza\nBuilding 3";
        var body = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_userSchemas,
                    userName = "ada",
                    addresses = new[]
                    {
                        new
                        {
                            formatted,
                            streetAddress = street,
                        },
                    },
                }));

        // Act
        var input = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        var address = input
            .WritableAttributes
            .GetProperty("addresses")[0];

        Assert.Equal(
            formatted,
            address
                .GetProperty("formatted")
                .GetString());

        Assert.Equal(
            street,
            address
                .GetProperty("streetAddress")
                .GetString());
    }
}
