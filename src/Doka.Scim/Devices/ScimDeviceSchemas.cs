namespace Doka.Scim;

/// <summary>Registered Device and EndpointApp schema definitions from RFC 9944.</summary>
[PublicAPI]
public static class ScimDeviceSchemas
{
    /// <summary>The minimal SCIM device schema.</summary>
    public static ScimSchemaDefinition Device { get; } = new(
        ScimSchemaUris.Device,
        "Device",
        [
            new ScimAttributeDefinition(
                ScimAttributeNames.DisplayName,
                ScimAttributeType.Text,
                caseExact: false,
                description: "Human-readable device name."),
            new ScimAttributeDefinition(
                ScimAttributeNames.Active,
                ScimAttributeType.Boolean,
                required: true,
                description: "Whether the device is intended to be operational."),
            new ScimAttributeDefinition(
                ScimAttributeNames.MudUrl,
                ScimAttributeType.Text,
                caseExact: true,
                description: "URL of the device manufacturer's usage description."),
            ScimCoreAttributes.Groups,
        ],
        "A device provisioned for network access.");

    /// <summary>The SCIM endpoint application schema.</summary>
    public static ScimSchemaDefinition EndpointApp { get; } = new(
        ScimSchemaUris.EndpointApp,
        "EndpointApp",
        [
            new ScimAttributeDefinition(
                ScimAttributeNames.ApplicationType,
                ScimAttributeType.Text,
                required: true,
                caseExact: false,
                mutability: ScimMutability.Immutable,
                canonicalValues: [ScimCanonicalValues.DeviceControl, ScimCanonicalValues.Telemetry],
                description: "The service role assigned to the application."),
            new ScimAttributeDefinition(
                ScimAttributeNames.ApplicationName,
                ScimAttributeType.Text,
                required: true,
                caseExact: false,
                description: "Human-readable application name."),
            new ScimAttributeDefinition(
                ScimAttributeNames.ClientToken,
                ScimAttributeType.Text,
                caseExact: true,
                mutability: ScimMutability.ReadOnly,
                requiresProtectedStorage: true,
                description: "Server-issued credential for the application."),
            new ScimAttributeDefinition(
                ScimAttributeNames.CertificateInfo,
                ScimAttributeType.Complex,
                description: "Certificate binding for application access.",
                subAttributes:
                [
                    new ScimAttributeDefinition(
                        ScimAttributeNames.RootCa,
                        ScimAttributeType.Text,
                        caseExact: true,
                        description: "Base64-encoded trust anchor certificate."),
                    new ScimAttributeDefinition(
                        ScimAttributeNames.SubjectName,
                        ScimAttributeType.Text,
                        caseExact: false,
                        description: "Certificate subject DN or DNS subject alternative name."),
                ]),
            ScimCoreAttributes.Groups,
        ],
        "An application that controls devices or receives telemetry.");

    /// <summary>Optional extension containers on the Device resource itself.</summary>
    /// <remarks>
    ///     WHY: RFC 9944 marks the MAC addresses and the IRK unique with "Manufacturer" and the enterprise endpoints
    ///     with "Enterprise", values RFC 7643 section 7 does not define. The provider is the enterprise's system and
    ///     enforces them, so it publishes "server".
    ///     https://www.rfc-editor.org/rfc/rfc9944#section-7.1.1
    /// </remarks>
    public static ImmutableArray<ScimSchemaDefinition> DeviceExtensions { get; } =
    [
        new(
            ScimSchemaUris.Ble,
            "BLE Extension",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.DeviceMacAddress,
                    ScimAttributeType.Text,
                    required: true,
                    caseExact: false,
                    uniqueness: ScimUniqueness.Server,
                    description: "Six colon-separated hexadecimal address octets."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.IsRandom,
                    ScimAttributeType.Boolean,
                    description: "Whether the Bluetooth address is random. The default is false."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.SeparateBroadcastAddress,
                    ScimAttributeType.Text,
                    multiValued: true,
                    caseExact: false,
                    description: "Alternative advertising addresses when no IRK is provided."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.Irk,
                    ScimAttributeType.Text,
                    caseExact: false,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never,
                    uniqueness: ScimUniqueness.Server,
                    description: "Identity resolving key for private random addresses."),
                new ScimAttributeDefinition(
                    "mobility",
                    ScimAttributeType.Boolean,
                    description: "Whether the device may roam between access points."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.VersionSupport,
                    ScimAttributeType.Text,
                    multiValued: true,
                    required: true,
                    caseExact: false,
                    description: "Supported Bluetooth versions."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.PairingMethods,
                    ScimAttributeType.Text,
                    multiValued: true,
                    required: true,
                    caseExact: true,
                    description: "Schema identifiers for pairing methods offered by the device."),
            ]),
        new(
            ScimSchemaUris.Dpp,
            "Wi-Fi Easy Connect",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.DppVersion,
                    ScimAttributeType.WholeNumber,
                    required: true,
                    description: "DPP protocol version."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.BootstrapKey,
                    ScimAttributeType.Text,
                    required: true,
                    caseExact: true,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never,
                    description: "Base64-encoded ECDH bootstrap public key."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.DeviceMacAddress,
                    ScimAttributeType.Text,
                    caseExact: false,
                    uniqueness: ScimUniqueness.Server,
                    description: "Device MAC address for DPP bootstrap."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.SerialNumber,
                    ScimAttributeType.Text,
                    caseExact: false,
                    description: "Alphanumeric device serial number."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.BootstrappingMethod,
                    ScimAttributeType.Text,
                    multiValued: true,
                    caseExact: false,
                    description: "Supported bootstrap methods."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.ClassChannel,
                    ScimAttributeType.Text,
                    multiValued: true,
                    caseExact: false,
                    description: "Operating class and channel pairs."),
            ]),
        new(
            ScimSchemaUris.EthernetMab,
            "Ethernet MAB",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.DeviceMacAddress,
                    ScimAttributeType.Text,
                    required: true,
                    caseExact: false,
                    description: "Ethernet address provisioned for MAC authentication bypass."),
            ]),
        new(
            ScimSchemaUris.FidoDeviceOnboard,
            "FIDO Device Onboard",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.FdoVoucher,
                    ScimAttributeType.Text,
                    required: true,
                    caseExact: false,
                    mutability: ScimMutability.WriteOnly,
                    returned: ScimReturned.Never,
                    description: "PEM-encoded FIDO Device Onboard ownership voucher."),
            ]),
        new(
            ScimSchemaUris.Zigbee,
            "Zigbee",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.DeviceEui64Address,
                    ScimAttributeType.Text,
                    required: true,
                    caseExact: false,
                    description: "Eight colon-separated hexadecimal octets of the device EUI-64."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.VersionSupport,
                    ScimAttributeType.Text,
                    multiValued: true,
                    required: true,
                    caseExact: false,
                    description: "Supported Zigbee versions."),
            ]),
        new(
            ScimSchemaUris.EndpointApplications,
            "Application Endpoint Extension",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.DeviceControlEnterpriseEndpoint,
                    ScimAttributeType.Text,
                    required: true,
                    caseExact: true,
                    mutability: ScimMutability.ReadOnly,
                    uniqueness: ScimUniqueness.Server,
                    description: "Enterprise-assigned URL for device control."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.TelemetryEnterpriseEndpoint,
                    ScimAttributeType.Text,
                    caseExact: true,
                    mutability: ScimMutability.ReadOnly,
                    uniqueness: ScimUniqueness.Server,
                    description: "Enterprise-assigned URL for telemetry."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.Applications,
                    ScimAttributeType.Complex,
                    multiValued: true,
                    required: true,
                    description: "Endpoint applications associated with the device.",
                    subAttributes:
                    [
                        new ScimAttributeDefinition(
                            ScimAttributeNames.Value,
                            ScimAttributeType.Text,
                            required: true,
                            caseExact: false,
                            description: "UUID of the endpoint application."),
                        new ScimAttributeDefinition(
                            ScimAttributeNames.Ref,
                            ScimAttributeType.Reference,
                            required: true,
                            caseExact: true,
                            mutability: ScimMutability.ReadOnly,
                            referenceTypes: [ScimResourceTypeNames.EndpointApp],
                            description: "SCIM URI of the referenced endpoint application."),
                    ]),
            ]),
    ];

    /// <summary>Pairing method schemas whose values are nested inside the BLE extension.</summary>
    public static ImmutableArray<ScimSchemaDefinition> BlePairingMethods { get; } =
    [
        new(ScimSchemaUris.PairingNull, "Pairing Null", []),
        new(
            ScimSchemaUris.PairingJustWorks,
            "Just Works Auth BLE",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.Key,
                    ScimAttributeType.WholeNumber,
                    required: true,
                    caseExact: false,
                    mutability: ScimMutability.Immutable,
                    description: "Required explicit JSON null marker for Just Works pairing."),
            ]),
        new(
            ScimSchemaUris.PairingPassKey,
            "Passkey Pairing for BLE",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.Key,
                    ScimAttributeType.WholeNumber,
                    required: true,
                    caseExact: false,
                    requiresProtectedStorage: true,
                    description: "A passkey from 0 to 999999, presented to Bluetooth in six decimal digits."),
            ]),
        new(
            ScimSchemaUris.PairingOob,
            "Out-of-Band Pairing for BLE",
            [
                new ScimAttributeDefinition(
                    ScimAttributeNames.Key,
                    ScimAttributeType.Text,
                    required: true,
                    caseExact: true,
                    requiresProtectedStorage: true,
                    description: "Key obtained over an out-of-band channel."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.RandomNumber,
                    ScimAttributeType.WholeNumber,
                    required: true,
                    requiresProtectedStorage: true,
                    description: "Nonce supplied with the key."),
                new ScimAttributeDefinition(
                    ScimAttributeNames.ConfirmationNumber,
                    ScimAttributeType.WholeNumber,
                    requiresProtectedStorage: true,
                    description: "Optional confirmation number."),
            ]),
    ];

    /// <summary>All registered device, application, extension and pairing schema definitions.</summary>
    public static ImmutableArray<ScimSchemaDefinition> All => ScimDeviceSchemaIndex.All;

    /// <summary>Recognizes the required JSON null marker inside the BLE Just Works method.</summary>
    public static bool IsExplicitNullMarker(
        ScimSchemaDefinition schema,
        ScimAttributeDefinition attribute
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(attribute);

        return schema.Id == ScimSchemaUris.PairingJustWorks && attribute.Name == ScimAttributeNames.Key;
    }

    /// <summary>
    ///     Resolves a pairing schema nested inside the BLE extension registered on this Device resource type.
    /// </summary>
    public static bool TryGetPairingSchema(
        ScimResourceTypeDefinition type,
        string? schemaId,
        [NotNullWhen(true)] out ScimSchemaDefinition? parent,
        [NotNullWhen(true)] out ScimSchemaDefinition? pairing
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        parent = null;
        pairing = null;
        if (type.BaseSchema.Id != Device.Id
            || schemaId is null)
        {
            return false;
        }

        pairing = BlePairingMethods.FirstOrDefault(method => method.Id.Equals(
            schemaId,
            StringComparison.OrdinalIgnoreCase));

        if (pairing is null)
        {
            return false;
        }

        parent = type.Extensions.FirstOrDefault(extension => extension.Schema.Id == ScimSchemaUris.Ble)
            ?.Schema;

        return parent is not null;
    }

    /// <summary>Resolves a registered pairing container on the BLE parent schema.</summary>
    public static bool TryGetBlePairingMethod(
        ScimSchemaDefinition parent,
        string schemaId,
        [NotNullWhen(true)] out ScimSchemaDefinition? pairing
    )
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(schemaId);
        pairing = parent.Id == ScimSchemaUris.Ble
            ? BlePairingMethods.FirstOrDefault(method => method.Id.Equals(schemaId, StringComparison.Ordinal))
            : null;

        return pairing is not null;
    }
}
