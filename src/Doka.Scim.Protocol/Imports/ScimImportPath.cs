namespace Doka.Scim.Protocol.Importing;

internal static class ScimImportPath
{
    internal static ImmutableArray<string> Bind(
        IEnumerable<string> path,
        string parameter
    )
    {
        ArgumentNullException.ThrowIfNull(path, parameter);
        var segments = path.ToImmutableArray();
        if (segments.IsEmpty)
        {
            throw new ArgumentException("Expected a nonempty import path.", parameter);
        }

        foreach (var segment in segments)
        {
            ArgumentException.ThrowIfNullOrEmpty(segment, parameter);
            try
            {
                _ = ScimImportEncoding.Utf8.GetByteCount(segment);
            }
            catch (EncoderFallbackException)
            {
                throw new ArgumentException("Expected a well-formed Unicode import path.", parameter);
            }
        }

        return segments;
    }

    /// <summary>
    ///     Binds the path of a Group's member keys, or returns an empty path when the format carries no members.
    /// </summary>
    internal static ImmutableArray<string> BindMemberKeys(
        ScimResourceTypeDefinition type,
        IEnumerable<string>? path,
        string parameter
    )
    {
        if (path is null)
        {
            return [];
        }

        return type.BaseSchema.Id == ScimIdentitySchemas.Group.Id
            ? Bind(path, parameter)
            : throw new ArgumentException("Only a Group format can carry member keys.", parameter);
    }

    internal static bool TryRead(
        JsonElement input,
        ImmutableArray<string> path,
        out JsonElement value
    )
    {
        value = input;
        foreach (var segment in path)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (!value.TryGetProperty(segment, out value))
                {
                    return false;
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                if (!ScimJsonInput.TryParseArrayIndex(segment, out var index)
                    || index >= value.GetArrayLength())
                {
                    return false;
                }

                value = value[index];
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Reads the key at the path of a record: a nonblank string, or the raw text of a number; null otherwise.
    /// </summary>
    internal static string? ReadKey(
        JsonElement record,
        ImmutableArray<string> path
    )
    {
        if (!TryRead(record, path, out var value))
        {
            return null;
        }

        var key = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };

        return string.IsNullOrWhiteSpace(key)
            ? null
            : key;
    }
}
