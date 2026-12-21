namespace Doka.Scim;

/// <summary>The schema URIs of RFC 7643 and RFC 9944 that resources and discovery documents name.</summary>
[PublicAPI]
public static class ScimSchemaUris
{
    private const string Core = "urn:ietf:params:scim:schemas:core:2.0:";
    private const string Extension = "urn:ietf:params:scim:schemas:extension:";
    private const string DeviceExtension = ":2.0:Device";

    /// <summary>The core User schema.</summary>
    public const string User = Core + "User";

    /// <summary>The core Group schema.</summary>
    public const string Group = Core + "Group";

    /// <summary>The enterprise User extension.</summary>
    public const string EnterpriseUser = Extension + "enterprise:2.0:User";

    /// <summary>The schema of schema definitions.</summary>
    public const string Schema = Core + "Schema";

    /// <summary>The schema of resource type definitions.</summary>
    public const string ResourceType = Core + "ResourceType";

    /// <summary>The schema of the service provider configuration.</summary>
    public const string ServiceProviderConfig = Core + "ServiceProviderConfig";

    /// <summary>The core Device schema.</summary>
    public const string Device = Core + "Device";

    /// <summary>The core EndpointApp schema.</summary>
    public const string EndpointApp = Core + "EndpointApp";

    /// <summary>The Bluetooth Low Energy Device extension.</summary>
    public const string Ble = Extension + "ble" + DeviceExtension;

    /// <summary>The Wi-Fi Easy Connect Device extension.</summary>
    public const string Dpp = Extension + "dpp" + DeviceExtension;

    /// <summary>The Zigbee Device extension.</summary>
    public const string Zigbee = Extension + "zigbee" + DeviceExtension;

    /// <summary>The Ethernet MAB Device extension.</summary>
    public const string EthernetMab = Extension + "ethernet-mab" + DeviceExtension;

    /// <summary>The FIDO Device Onboard extension.</summary>
    public const string FidoDeviceOnboard = Extension + "fido-device-onboard" + DeviceExtension;

    /// <summary>The BLE pairing method without authentication data.</summary>
    public const string PairingNull = Extension + "pairingNull" + DeviceExtension;

    /// <summary>The BLE Just Works pairing method.</summary>
    public const string PairingJustWorks = Extension + "pairingJustWorks" + DeviceExtension;

    /// <summary>The BLE passkey pairing method, which declares the confidential six-digit passkey.</summary>
    public const string PairingPassKey = Extension + "pairingPassKey" + DeviceExtension;

    /// <summary>The BLE out-of-band pairing method.</summary>
    public const string PairingOob = Extension + "pairingOOB" + DeviceExtension;

    /// <summary>The extension for the enterprise service assignment and EndpointApp references of a Device.</summary>
    public const string EndpointApplications = Extension + "endpointAppsExt" + DeviceExtension;
}
