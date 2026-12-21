namespace Doka.Scim;

public static partial class ScimDeviceValueValidator
{
    private static string? ValidateBluetooth(
        JsonElement value
    )
    {
        var address = Member(value, ScimAttributeNames.DeviceMacAddress);
        if (!IsAddress(address, 6))
        {
            return ScimAttributeNames.DeviceMacAddress;
        }

        var hasIrk = Assigned(value, ScimAttributeNames.Irk)
            .HasValue;

        if (Assigned(value, ScimAttributeNames.SeparateBroadcastAddress) is { } broadcast)
        {
            if (broadcast.ValueKind != JsonValueKind.Array
                || broadcast
                    .EnumerateArray()
                    .Any(entry => !IsAddress(entry, 6)))
            {
                return ScimAttributeNames.SeparateBroadcastAddress;
            }

            if (broadcast.GetArrayLength() > 0 && hasIrk)
            {
                return ScimAttributeNames.SeparateBroadcastAddress;
            }
        }

        var random = Member(value, ScimAttributeNames.IsRandom)
                .ValueKind
            == JsonValueKind.True;

        if (hasIrk && !random)
        {
            return ScimAttributeNames.Irk;
        }

        if (random && !ValidRandomAddress(address.GetRequiredString(), hasIrk))
        {
            return ScimAttributeNames.DeviceMacAddress;
        }

        var methods = Member(value, ScimAttributeNames.PairingMethods);
        if (methods.ValueKind != JsonValueKind.Array
            || methods.GetArrayLength() == 0)
        {
            return ScimAttributeNames.PairingMethods;
        }

        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in methods.EnumerateArray())
        {
            if (Text(element) is not { } id
                || !Uri.IsWellFormedUriString(id, UriKind.Absolute))
            {
                return ScimAttributeNames.PairingMethods;
            }

            selected.Add(id);
        }

        foreach (var method in ScimDeviceSchemas.BlePairingMethods)
        {
            var body = Assigned(value, method.Id);
            if (!selected.Contains(method.Id))
            {
                if (body.HasValue)
                {
                    return method.Id;
                }

                continue;
            }

            if (body is null
                && method.Attributes.IsEmpty)
            {
                continue;
            }

            if (body is not { ValueKind: JsonValueKind.Object } pairing)
            {
                return method.Id;
            }

            if (ValidateObject(method, pairing) is { } error)
            {
                return $"{method.Id}:{error}";
            }
        }

        return null;
    }

    private static bool ValidRandomAddress(
        string address,
        bool hasIrk
    )
    {
        // WHY: The RPA's prand occupies the first three octets; its hash is outside the random bits.
        var octets = hasIrk
            ? 3
            : 6;

        long prefix = 0;
        for (var index = 0; index < octets; index++)
        {
            prefix = (prefix << 8)
                | byte.Parse(address.AsSpan(index * 3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        var randomBits = octets * 8 - 2;
        var mask = (1L << randomBits) - 1;
        var randomPart = prefix & mask;
        var expectedClass = hasIrk
            ? 0b01
            : 0b11;

        return prefix >> randomBits == expectedClass && randomPart != 0 && randomPart != mask;
    }
}
