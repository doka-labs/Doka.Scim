namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Judges the version a database server reports against the version the SQL is generated for.</summary>
internal static class ScimServerVersion
{
    /// <summary>Reads the leading version number of the reported text, or null when it starts with none.</summary>
    internal static Version? Read(
        string reported
    )
    {
        var end = 0;
        while (end < reported.Length
            && (char.IsAsciiDigit(reported[end]) || reported[end] == '.'))
        {
            end++;
        }

        var number = reported
            .AsSpan(0, end)
            .TrimEnd('.');

        if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var major))
        {
            return new Version(major, 0);
        }

        return Version.TryParse(number, out var version)
            ? version
            : null;
    }

    /// <summary>
    ///     Reads the text between two marks of the description the database provider gives of its options, or null when
    ///     it holds none.
    /// </summary>
    internal static string? ReadProvider(
        IDbContextOptions options,
        string start,
        char end
    )
    {
        // WHY: The providers publish the version their SQL targets only in the text EF logs about them.
        var text = options.Extensions.FirstOrDefault(extension => extension.Info.IsDatabaseProvider)
                ?.Info.LogFragment
            ?? string.Empty;

        var from = text.IndexOf(start, StringComparison.Ordinal);
        if (from < 0)
        {
            return null;
        }

        from += start.Length;
        var to = text.IndexOf(end, from);

        return to < 0
            ? text[from..]
            : text[from..to];
    }

    /// <summary>Describes why the server is too old, or returns null.</summary>
    /// <param name="engine">The name of the engine.</param>
    /// <param name="reported">The version text of the server.</param>
    /// <param name="oldest">The oldest line the store supports.</param>
    /// <param name="configured">The line the SQL is generated for.</param>
    internal static string? DescribeTooOld(
        string engine,
        string reported,
        Version oldest,
        Version configured
    )
    {
        // WHY: A proxy can report any text. A text without a number says nothing about the server behind it.
        if (Read(reported) is not { } version)
        {
            return null;
        }

        if (version < oldest)
        {
            return $"The SCIM store requires {engine} {oldest} or later, but the server reports {reported}.";
        }

        // WHY: The SQL depends on the release line only, so a server may be behind the configured patch level.
        var line = new Version(configured.Major, configured.Minor);

        return version < line
            ? $"The context generates SQL for {engine} {line}, but the server reports {reported}. Pass the version of "
            + "the server to the SCIM adapter."
            : null;
    }
}
