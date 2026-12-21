namespace Doka.Scim;

/// <summary>Validates device-specific wire values after common field resolution on an effective write state.</summary>
[PublicAPI]
public static partial class ScimDeviceValueValidator
{
    /// <summary>
    ///     Finds the first field violating an RFC 9944 profile rule. Only registered paths can be returned.
    /// </summary>
    /// <remarks>
    ///     Input is the complete object for the resolved schema after generic validation, authorization,
    ///     read-only value processing, and PATCH merging. A successful result describes local representation only.
    /// </remarks>
    public static string? FindInvalidPath(
        ScimSchemaDefinition schema,
        JsonElement value
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        var registered = ScimDeviceSchemas.All.FirstOrDefault(candidate => candidate.Id == schema.Id);
        if (registered is null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return schema.Id;
        }

        var path = ValidateObject(registered, value);

        return path is null || path.StartsWith("urn:", StringComparison.Ordinal)
            ? path
            : $"{schema.Id}:{path}";
    }

    /// <summary>Formats the assigned numeric passkey for a Bluetooth consumer.</summary>
    public static string FormatPassKey(
        int passKey
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(passKey);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(passKey, 999999);

        return passKey.ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string? ValidateObject(
        ScimSchemaDefinition schema,
        JsonElement value
    )
    {
        if (schema == ScimDeviceSchemas.Device)
        {
            if (Assigned(value, ScimAttributeNames.MudUrl) is { } mud
                && (!HasAbsoluteUrl(mud)
                    || !Uri.TryCreate(Text(mud), UriKind.Absolute, out var url)
                    || url.Scheme != Uri.UriSchemeHttps))
            {
                return ScimAttributeNames.MudUrl;
            }

            foreach (var extension in ScimDeviceSchemas.DeviceExtensions)
            {
                if (Assigned(value, extension.Id) is not { } body)
                {
                    continue;
                }

                if (body.ValueKind != JsonValueKind.Object)
                {
                    return extension.Id;
                }

                if (ValidateObject(extension, body) is { } error)
                {
                    return error.StartsWith("urn:", StringComparison.Ordinal)
                        ? error
                        : $"{extension.Id}:{error}";
                }
            }

            return null;
        }

        if (schema == ScimDeviceSchemas.EndpointApp)
        {
            return ValidateEndpointApp(value);
        }

        return schema.Id switch
        {
            ScimSchemaUris.Ble => ValidateBluetooth(value),
            ScimSchemaUris.PairingJustWorks => Member(value, ScimAttributeNames.Key)
                    .ValueKind
                == JsonValueKind.Null
                    ? null
                    : ScimAttributeNames.Key,
            ScimSchemaUris.PairingPassKey => IsPassKey(Member(value, ScimAttributeNames.Key))
                ? null
                : ScimAttributeNames.Key,
            ScimSchemaUris.Dpp => ValidateDpp(value),
            ScimSchemaUris.EthernetMab => IsAddress(Member(value, ScimAttributeNames.DeviceMacAddress), 6)
                ? null
                : ScimAttributeNames.DeviceMacAddress,
            ScimSchemaUris.Zigbee => IsAddress(Member(value, ScimAttributeNames.DeviceEui64Address), 8)
                ? null
                : ScimAttributeNames.DeviceEui64Address,
            ScimSchemaUris.EndpointApplications => ValidateApplications(value),
            ScimSchemaUris.FidoDeviceOnboard => IsVoucher(Member(value, ScimAttributeNames.FdoVoucher))
                ? null
                : ScimAttributeNames.FdoVoucher,
            _ => null,
        };
    }

    private static string? ValidateEndpointApp(
        JsonElement value
    )
    {
        var role = Text(Member(value, ScimAttributeNames.ApplicationType));
        if (!string.Equals(role, ScimCanonicalValues.Telemetry, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(role, ScimCanonicalValues.DeviceControl, StringComparison.OrdinalIgnoreCase))
        {
            return ScimAttributeNames.ApplicationType;
        }

        if (Assigned(value, ScimAttributeNames.ClientToken) is { } token
            && (Text(token) is not { } text
                || text
                    .EnumerateRunes()
                    .Count()
                > 500))
        {
            return ScimAttributeNames.ClientToken;
        }

        if (Assigned(value, ScimAttributeNames.CertificateInfo) is not { } info)
        {
            return null;
        }

        if (info.ValueKind != JsonValueKind.Object)
        {
            return ScimAttributeNames.CertificateInfo;
        }

        // WHY: The prose of RFC 9944 section 6.3.1 makes subjectName optional, against its Table 2.
        // https://www.rfc-editor.org/rfc/rfc9944#section-6.3.1
        if (Assigned(info, ScimAttributeNames.SubjectName) is { } subject
            && (Text(subject) is not { } name || !ScimCertificateSubjectName.IsValid(name)))
        {
            return ScimAttributePaths.CertificateInfoSubjectName;
        }

        return Assigned(info, ScimAttributeNames.RootCa) is { } root
            && !ScimDeviceCredentialFormats.IsCertificate(Text(root))
                ? ScimAttributePaths.CertificateInfoRootCa
                : null;
    }

    private static string? ValidateDpp(
        JsonElement value
    )
    {
        if (Assigned(value, ScimAttributeNames.DeviceMacAddress) is { } address
            && !IsAddress(address, 6))
        {
            return ScimAttributeNames.DeviceMacAddress;
        }

        if (!ScimDeviceCredentialFormats.IsDppPublicKey(Text(Member(value, ScimAttributeNames.BootstrapKey))))
        {
            return ScimAttributeNames.BootstrapKey;
        }

        if (Assigned(value, ScimAttributeNames.SerialNumber) is { } serial
            && (Text(serial) is not { Length: > 0 } number
                || !number
                    .EnumerateRunes()
                    .All(Rune.IsLetterOrDigit)))
        {
            return ScimAttributeNames.SerialNumber;
        }

        if (Assigned(value, ScimAttributeNames.ClassChannel) is { } pairs
            && (pairs.ValueKind != JsonValueKind.Array
                || pairs
                    .EnumerateArray()
                    .Any(item => !IsClassChannel(Text(item)))))
        {
            return ScimAttributeNames.ClassChannel;
        }

        return null;
    }

    private static bool IsClassChannel(
        string? value
    )
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var divider = value.IndexOf('/', StringComparison.Ordinal);

        return divider > 0
            && divider < value.Length - 1
            && !value
                .AsSpan(0, divider)
                .ContainsAnyExceptInRange('0', '9')
            && !value
                .AsSpan(divider + 1)
                .ContainsAnyExceptInRange('0', '9');
    }

    private static string? ValidateApplications(
        JsonElement value
    )
    {
        if (!HasAbsoluteUrl(Member(value, ScimAttributeNames.DeviceControlEnterpriseEndpoint)))
        {
            return ScimAttributeNames.DeviceControlEnterpriseEndpoint;
        }

        if (Assigned(value, ScimAttributeNames.TelemetryEnterpriseEndpoint) is { } endpoint
            && !HasAbsoluteUrl(endpoint))
        {
            return ScimAttributeNames.TelemetryEnterpriseEndpoint;
        }

        var applications = Member(value, ScimAttributeNames.Applications);
        if (applications.ValueKind != JsonValueKind.Array
            || applications.GetArrayLength() == 0)
        {
            return ScimAttributeNames.Applications;
        }

        foreach (var application in applications.EnumerateArray())
        {
            var id = Text(Member(application, ScimAttributeNames.Value));
            if (id?.Length != 36
                || !Guid.TryParseExact(id, "D", out _))
            {
                return ScimAttributePaths.ApplicationsValue;
            }

            var reference = Text(Member(application, ScimAttributeNames.Ref));
            if (string.IsNullOrEmpty(reference)
                || !ScimReferenceUri.TryParse(reference, out var address)
                || !ScimReferenceUri.IsHttpTarget(address))
            {
                return ScimAttributePaths.ApplicationsRef;
            }
        }

        return null;
    }

    private static bool HasAbsoluteUrl(
        JsonElement value
    ) => Text(value) is { } text && Uri.IsWellFormedUriString(text, UriKind.Absolute);

    private static bool IsVoucher(
        JsonElement value
    )
    {
        if (Text(value) is not { } text)
        {
            return false;
        }

        var pem = text
            .AsSpan()
            .Trim();

        return PemEncoding.TryFind(pem, out var fields)
            && fields.Location.GetOffsetAndLength(pem.Length) == (0, pem.Length)
            && pem[fields.Label] is "OWNERSHIP VOUCHER"
            && fields.DecodedDataLength > 0;
    }

    private static bool IsAddress(
        JsonElement value,
        int octets
    )
    {
        var text = Text(value);
        if (text?.Length != octets * 3 - 1)
        {
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            if (i % 3 == 2
                ? text[i] != ':'
                : !char.IsAsciiHexDigit(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPassKey(
        JsonElement value
    ) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var key) && key is >= 0 and <= 999999;

    private static string? Text(
        JsonElement value
    ) => value.ValueKind == JsonValueKind.String
        ? value.GetString()
        : null;

    private static JsonElement? Assigned(
        JsonElement obj,
        string name
    )
    {
        var property = Member(obj, name);

        return property.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? null
            : property;
    }

    private static JsonElement Member(
        JsonElement obj,
        string name
    )
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in obj.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value;
                }
            }
        }

        return default;
    }
}
