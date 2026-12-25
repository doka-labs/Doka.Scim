using System.Collections.Generic;
using System.Text.Json;

namespace Doka.Scim.Tests.Devices;

public sealed partial class ScimDeviceValueValidatorTests
{
    private const string VoucherEnvelope = "-----BEGIN OWNERSHIP VOUCHER-----\nAQID\n-----END OWNERSHIP VOUCHER-----";

    [Fact]
    public void FindInvalidPath_DeviceWithInvalidExtensionValue_ReturnsExtensionAttributePath()
    {
        // Arrange
        const string unknownValue = "private-customer-value";
        var json = JsonSerializer.Serialize(
            new Dictionary<string, object>
            {
                ["active"] = true,
                [ExtensionId("zigbee")] = new { deviceEui64Address = unknownValue },
            });

        using var document = JsonDocument.Parse(json);

        // Act
        var invalidPath = ScimDeviceValueValidator.FindInvalidPath(ScimDeviceSchemas.Device, document.RootElement);

        // Assert
        Assert.Equal(ExtensionId("zigbee") + ":deviceEui64Address", invalidPath);
    }

    [Fact]
    public void FindInvalidPath_HttpsMudUrl_ReturnsNull()
    {
        // Arrange
        using var document = JsonDocument.Parse(
            JsonSerializer.Serialize(new { mudUrl = "https://manufacturer.example/device-mud.json" }));

        // Act
        var invalidPath = ScimDeviceValueValidator.FindInvalidPath(ScimDeviceSchemas.Device, document.RootElement);

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("http://manufacturer.example/device-mud.json")]
    [InlineData("urn:example:device")]
    [InlineData("/mud.json")]
    [InlineData("https://manufacturer.example/ger\u00e4t.json")]
    public void FindInvalidPath_MudUrlWithoutHttpsScheme_ReturnsMudUrlPath(
        string url
    )
    {
        // Arrange
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new { mudUrl = url }));

        // Act
        var invalidPath = ScimDeviceValueValidator.FindInvalidPath(ScimDeviceSchemas.Device, document.RootElement);

        // Assert
        Assert.Equal(ScimDeviceSchemas.Device.Id + ":mudUrl", invalidPath);
    }

    [Theory]
    [InlineData("MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgADURzxmttZoIRIPWGoQMV00XHWCAQIhXruVWOz0NjlkIA=")]
    [InlineData("MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgACaxfR8uEsQkf4vOblY6RA8ncDfYEt6zOg9KE5RdiYwpY=")]
    [InlineData("MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgADaxfR8uEsQkf4vOblY6RA8ncDfYEt6zOg9KE5RdiYwpY=")]
    [InlineData("MEYwEAYHKoZIzj0CAQYFK4EEACIDMgACqofKIr6LBTeOscce8yCtdG4dO2KLp5uYWfdB4IJUKjhVAvJdv1UpbDpUXjhydgq3")]
    [InlineData("MEYwEAYHKoZIzj0CAQYFK4EEACIDMgADqofKIr6LBTeOscce8yCtdG4dO2KLp5uYWfdB4IJUKjhVAvJdv1UpbDpUXjhydgq3")]
    [InlineData(
        "MFgwEAYHKoZIzj0CAQYFK4EEACMDRAACAMaFjga3BATpzZ4+y2YjlbRCnGSBOQU/"
        + "tSH4KK9ga009uqFLXnfv51ko/h3BJ6L/qN4zSLPBhWpCm/l+fjHC5b1m")]
    [InlineData(
        "MFgwEAYHKoZIzj0CAQYFK4EEACMDRAADAMaFjga3BATpzZ4+y2YjlbRCnGSBOQU/"
        + "tSH4KK9ga009uqFLXnfv51ko/h3BJ6L/qN4zSLPBhWpCm/l+fjHC5b1m")]
    public void FindInvalidPath_DppBootstrapKeyOnItsCurve_ReturnsNull(
        string bootstrapKey
    )
    {
        // Act
        var invalidPath = Check("dpp", BootstrapPayload(bootstrapKey));

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData("MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgAC/////wAAAAEAAAAAAAAAAAAAAAD///////////////8=")]
    [InlineData("MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgADAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAE=")]
    [InlineData("MEYwEAYHKoZIzj0CAQYFK4EEACIDMgAC//////////////////////////////////////////7/////AAAAAAAAAAD/////")]
    [InlineData("MEYwEAYHKoZIzj0CAQYFK4EEACIDMgADAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    [InlineData(
        "MFgwEAYHKoZIzj0CAQYFK4EEACMDRAACAf//////////////////////////////"
        + "////////////////////////////////////////////////////////")]
    [InlineData(
        "MFgwEAYHKoZIzj0CAQYFK4EEACMDRAADAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
        + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAD")]
    [InlineData("AQID")]
    [InlineData("CORRUPTED")]
    public void FindInvalidPath_DppBootstrapKeyOffItsCurveOrMalformed_ReturnsBootstrapKeyPath(
        string bootstrapKey
    )
    {
        // Act
        var invalidPath = Check("dpp", BootstrapPayload(bootstrapKey));

        // Assert
        Assert.Equal(ExtensionId("dpp") + ":bootstrapKey", invalidPath);
    }

    [Fact]
    public void FindInvalidPath_VoucherWithOneLabeledPemObject_ReturnsNull()
    {
        // Act
        var invalidPath = Check("fido-device-onboard", VoucherPayload(VoucherEnvelope));

        // Assert
        Assert.Null(invalidPath);
    }

    [Fact]
    public void FindInvalidPath_VoucherWithOtherPemLabel_ReturnsAPath()
    {
        // Arrange
        var otherLabel = VoucherEnvelope.Replace("OWNERSHIP VOUCHER", "PUBLIC KEY", StringComparison.Ordinal);

        // Act
        var invalidPath = Check("fido-device-onboard", VoucherPayload(otherLabel));

        // Assert
        Assert.NotNull(invalidPath);
    }

    [Fact]
    public void FindInvalidPath_VoucherWithTwoPemObjects_ReturnsAPath()
    {
        // Act
        var invalidPath = Check("fido-device-onboard", VoucherPayload(VoucherEnvelope + "\n" + VoucherEnvelope));

        // Assert
        Assert.NotNull(invalidPath);
    }

    [Fact]
    public void FindInvalidPath_EndpointApplicationIdAsUuidText_ReturnsNull()
    {
        // Act
        var invalidPath = Check("endpointAppsExt", ApplicationsPayload("A4877FE2-5011-46BB-BAA8-EFBA32C8789D"));

        // Assert
        Assert.Null(invalidPath);
    }

    [Theory]
    [InlineData(" A4877FE2-5011-46BB-BAA8-EFBA32C8789D")]
    [InlineData("A4877FE2501146BBBAA8EFBA32C8789D")]
    public void FindInvalidPath_EndpointApplicationIdPaddedOrWithoutHyphens_ReturnsAPath(
        string id
    )
    {
        // Act
        var invalidPath = Check("endpointAppsExt", ApplicationsPayload(id));

        // Assert
        Assert.NotNull(invalidPath);
    }

    [Fact]
    public void FindInvalidPath_EndpointApplicationWithoutServerAssignedReference_ReturnsReferencePath()
    {
        // Arrange
        const string input = """{"deviceControlEnterpriseEndpoint":"https://control.example","applications":["""
            + """{"value":"a4877fe2-5011-46bb-baa8-efba32c8789d"}]}""";

        // Act
        var invalidPath = Check("endpointAppsExt", input);

        // Assert
        Assert.Equal(ExtensionId("endpointAppsExt") + ":applications.$ref", invalidPath);
    }

    private static string BootstrapPayload(
        string bootstrapKey
    ) => JsonSerializer.Serialize(
        new
        {
            bootstrapKey,
            dppVersion = 2,
        });

    private static string VoucherPayload(
        string pem
    ) => JsonSerializer.Serialize(new { fdoVoucher = pem });

    private static string ApplicationsPayload(
        string id
    ) => JsonSerializer.Serialize(
        new
        {
            deviceControlEnterpriseEndpoint = "https://control.example.com",
            applications = new[]
            {
                new Dictionary<string, string>
                {
                    ["value"] = id,
                    ["$ref"] = "/EndpointApps/" + id,
                },
            },
        });
}
