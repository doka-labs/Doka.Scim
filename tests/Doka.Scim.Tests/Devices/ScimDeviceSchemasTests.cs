using System.Linq;

namespace Doka.Scim.Tests.Devices;

public sealed class ScimDeviceSchemasTests
{
    private static readonly ScimSchemaRegistry s_registry = new(ScimDeviceSchemas.All);

    [Fact]
    public void DeviceSchemas_RegisteredSets_HaveTwelveSchemasSixExtensionsAndFourPairingMethods()
    {
        // Act
        var all = ScimDeviceSchemas.All.Length;
        var extensions = ScimDeviceSchemas.DeviceExtensions.Length;
        var pairingMethods = ScimDeviceSchemas.BlePairingMethods.Length;

        // Assert
        Assert.Equal(12, all);
        Assert.Equal(6, extensions);
        Assert.Equal(4, pairingMethods);
    }

    [Fact]
    public void DeviceSchemas_DeviceExtensionsAndBlePairingMethods_DoNotOverlap()
    {
        // Act
        var shared = ScimDeviceSchemas.DeviceExtensions.Intersect(ScimDeviceSchemas.BlePairingMethods);

        // Assert
        Assert.Empty(shared);
    }

    [Theory]
    [MemberData(nameof(BlePairingMethodIdentityFields))]
    public void TryResolveAttribute_ResourceIdentityOnBlePairingMethod_ReturnsFalse(
        string methodId,
        string name
    )
    {
        // Act
        var resolved = s_registry.TryResolveAttribute(methodId, name, null, out _);

        // Assert
        Assert.False(resolved);
    }

    [Theory]
    [InlineData("ble", "deviceMacAddress,isRandom,separateBroadcastAddress,irk,mobility,versionSupport,pairingMethods")]
    [InlineData("dpp", "dppVersion,bootstrapKey,deviceMacAddress,serialNumber,bootstrappingMethod,classChannel")]
    [InlineData("ethernet-mab", "deviceMacAddress")]
    [InlineData("fido-device-onboard", "fdoVoucher")]
    [InlineData("zigbee", "deviceEui64Address,versionSupport")]
    [InlineData("endpointAppsExt", "deviceControlEnterpriseEndpoint,telemetryEnterpriseEndpoint,applications")]
    [InlineData("pairingNull", "")]
    [InlineData("pairingJustWorks", "key")]
    [InlineData("pairingPassKey", "key")]
    [InlineData("pairingOOB", "key,randomNumber,confirmationNumber")]
    public void TryResolveSchemaPrefix_DeviceExtension_ReturnsItsDeclaredAttributes(
        string token,
        string list
    )
    {
        // Arrange
        var names = list.Split(',', StringSplitOptions.RemoveEmptyEntries);

        // Act
        var resolved = s_registry.TryResolveSchemaPrefix(ExtensionId(token), out var schema);

        // Assert
        Assert.True(resolved);
        Assert.Equal(
            names.Order(StringComparer.Ordinal),
            schema
                ?.Attributes
                .Select(field => field.Name)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EndpointApp_CertificateInfo_IsOneOptionalObjectWithOptionalCaseInsensitiveSubject()
    {
        // Act
        var certificate = Attribute(ScimDeviceSchemas.EndpointApp.Id, "certificateInfo");
        var subject = Attribute(ScimDeviceSchemas.EndpointApp.Id, "certificateInfo", "subjectName");
        var rootCa = Attribute(ScimDeviceSchemas.EndpointApp.Id, "certificateInfo", "rootCA");

        // Assert
        Assert.Equal(ScimAttributeType.Complex, certificate.Type);
        Assert.False(certificate.MultiValued);
        Assert.False(certificate.Required);
        Assert.False(subject.Required);
        Assert.False(subject.CaseExact);
        Assert.True(rootCa.CaseExact);
    }

    [Fact]
    public void EndpointApp_ApplicationType_IsImmutableWithBothServiceRoles()
    {
        // Act
        var role = Attribute(ScimDeviceSchemas.EndpointApp.Id, "applicationType");

        // Assert
        Assert.Equal(ScimMutability.Immutable, role.Mutability);
        Assert.Equal(["deviceControl", "telemetry"], role.CanonicalValues.ToArray());
    }

    [Fact]
    public void EndpointApp_ClientToken_IsReadOnlyReturnableProtectedValue()
    {
        // Act
        var token = Attribute(ScimDeviceSchemas.EndpointApp.Id, "clientToken");

        // Assert
        Assert.Equal(ScimMutability.ReadOnly, token.Mutability);
        Assert.Equal(ScimReturned.Default, token.Returned);
        Assert.True(token.CaseExact);
        Assert.True(token.RequiresProtectedStorage);
    }

    [Theory]
    [InlineData("ble", "irk", false)]
    [InlineData("dpp", "bootstrapKey", true)]
    [InlineData("fido-device-onboard", "fdoVoucher", true)]
    public void DeviceExtension_WriteOnlyMaterial_IsProtectedAndNeverReturned(
        string extension,
        string name,
        bool required
    )
    {
        // Act
        var attribute = Attribute(ExtensionId(extension), name);

        // Assert
        Assert.Equal(ScimReturned.Never, attribute.Returned);
        Assert.True(attribute.RequiresProtectedStorage);
        Assert.Equal(ScimMutability.WriteOnly, attribute.Mutability);
        Assert.Equal(required, attribute.Required);
    }

    [Fact]
    public void Device_MudUrl_IsCaseExactText()
    {
        // Act
        var url = Attribute(ScimDeviceSchemas.Device.Id, "mudUrl");

        // Assert
        Assert.Equal(ScimAttributeType.Text, url.Type);
        Assert.True(url.CaseExact);
    }

    [Fact]
    public void Device_Active_IsRequired()
    {
        // Act
        var active = Attribute(ScimDeviceSchemas.Device.Id, "active");

        // Assert
        Assert.True(active.Required);
    }

    [Fact]
    public void Device_Groups_AreReadOnlyReferencesSharedWithEndpointApp()
    {
        // Act
        var groups = Attribute(ScimDeviceSchemas.Device.Id, "groups");
        var endpointGroups = Attribute(ScimDeviceSchemas.EndpointApp.Id, "groups");
        var reference = Attribute(ScimDeviceSchemas.Device.Id, "groups", "$ref");

        // Assert
        Assert.True(groups.MultiValued);
        Assert.Equal(ScimMutability.ReadOnly, groups.Mutability);
        Assert.Same(groups, endpointGroups);
        Assert.Equal(ScimAttributeType.Reference, reference.Type);
    }

    [Fact]
    public void EndpointAppsExtension_Applications_AreRequiredReadOnlyEndpointAppReferences()
    {
        // Arrange
        var id = ExtensionId("endpointAppsExt");

        // Act
        var applications = Attribute(id, "applications");
        var reference = Attribute(id, "applications", "$ref");
        var value = Attribute(id, "applications", "value");

        // Assert
        Assert.True(applications.MultiValued);
        Assert.True(applications.Required);
        Assert.True(reference.Required);
        Assert.Equal(ScimMutability.ReadOnly, reference.Mutability);
        Assert.Equal(["EndpointApp"], reference.ReferenceTypes.ToArray());
        Assert.False(value.CaseExact);
    }

    [Fact]
    public void TryResolveAttribute_ReferenceMemberWithoutDollarSign_ReturnsFalse()
    {
        // Act
        var resolved = s_registry.TryResolveAttribute(ExtensionId("endpointAppsExt"), "applications", "ref", out _);

        // Assert
        Assert.False(resolved);
    }

    [Fact]
    public void EndpointAppsExtension_EnterpriseEndpoints_AreTextAndOnlyDeviceControlIsRequired()
    {
        // Arrange
        var id = ExtensionId("endpointAppsExt");

        // Act
        var control = Attribute(id, "deviceControlEnterpriseEndpoint");
        var telemetry = Attribute(id, "telemetryEnterpriseEndpoint");

        // Assert
        Assert.True(control.Required);
        Assert.False(telemetry.Required);
        Assert.Equal(ScimAttributeType.Text, control.Type);
        Assert.Equal(ScimAttributeType.Text, telemetry.Type);
    }

    [Theory]
    [InlineData("pairingJustWorks", ScimMutability.Immutable)]
    [InlineData("pairingPassKey", ScimMutability.ReadWrite)]
    public void PairingMethod_Key_KeepsMutabilityOfItsMethod(
        string extension,
        ScimMutability mutability
    )
    {
        // Act
        var key = Attribute(ExtensionId(extension), "key");

        // Assert
        Assert.True(key.Required);
        Assert.Equal(ScimAttributeType.WholeNumber, key.Type);
        Assert.False(key.CaseExact);
        Assert.Equal(mutability, key.Mutability);
        Assert.Equal(ScimReturned.Default, key.Returned);
    }

    [Theory]
    [InlineData("pairingPassKey", "key", true)]
    [InlineData("pairingOOB", "key", true)]
    [InlineData("pairingOOB", "randomNumber", true)]
    [InlineData("pairingOOB", "confirmationNumber", true)]
    [InlineData("pairingJustWorks", "key", false)]
    public void PairingMethod_ReturnableCredential_IsStoredBySensitivity(
        string token,
        string field,
        bool protectedStorage
    )
    {
        // Act
        var definition = Attribute(ExtensionId(token), field);

        // Assert
        Assert.Equal(ScimReturned.Default, definition.Returned);
        Assert.Equal(protectedStorage, definition.RequiresProtectedStorage);
    }

    [Theory]
    [InlineData("ble", "deviceMacAddress", true, false)]
    [InlineData("ble", "isRandom", false, false)]
    [InlineData("ble", "separateBroadcastAddress", false, true)]
    [InlineData("ble", "versionSupport", true, true)]
    [InlineData("ble", "pairingMethods", true, true)]
    [InlineData("dpp", "deviceMacAddress", false, false)]
    [InlineData("ethernet-mab", "deviceMacAddress", true, false)]
    [InlineData("zigbee", "deviceEui64Address", true, false)]
    [InlineData("zigbee", "versionSupport", true, true)]
    public void DeviceExtension_Attribute_KeepsDeclaredCardinality(
        string extension,
        string name,
        bool required,
        bool multiValued
    )
    {
        // Act
        var field = Attribute(ExtensionId(extension), name);

        // Assert
        Assert.Equal(required, field.Required);
        Assert.Equal(multiValued, field.MultiValued);
    }

    public static TheoryData<string, string> BlePairingMethodIdentityFields()
    {
        var rows = new TheoryData<string, string>();
        foreach (var method in ScimDeviceSchemas.BlePairingMethods)
        {
            rows.Add(method.Id, "id");
            rows.Add(method.Id, "meta");
        }

        return rows;
    }

    private static string ExtensionId(
        string token
    ) => $"urn:ietf:params:scim:schemas:extension:{token}:2.0:Device";

    private static ScimAttributeDefinition Attribute(
        string schemaId,
        string name,
        string? child = null
    ) => s_registry.TryResolveAttribute(schemaId, name, child, out var result)
        ? result
        : throw new InvalidOperationException($"The device schemas do not declare {name}.");
}
