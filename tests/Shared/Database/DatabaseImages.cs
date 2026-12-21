// WHY: Linked sources compile in projects with different global usings, so they import what they use; in a
// project with matching global usings these directives look redundant, which the cleanup must not act on.
// ReSharper disable RedundantUsingDirective

#pragma warning disable IDE0005

// WHY: Each database test project links this file and uses only some of its members.
// ReSharper disable UnusedMember.Global
using System;
using System.IO;
using System.Reflection;

namespace Doka.Scim.TestInfrastructure;

/// <summary>
/// Reads the digest-pinned image of a service from the compose file that the linking project embeds under the
/// logical name <c>Scim.TestImages</c>. Each service name is a test target such as <c>mariadb123</c>.
/// </summary>
internal static class DatabaseImages
{
    private const string ImageKey = "    image: ";

    /// <summary>Returns the image reference of a service, such as <c>mariadb:12.3.4@sha256:...</c>.</summary>
    public static string Get(
        string service
    )
    {
        using var stream = Assembly
                .GetExecutingAssembly()
                .GetManifestResourceStream("Scim.TestImages")
            ?? throw new InvalidOperationException("The embedded compose file is missing.");

        using var reader = new StreamReader(stream);

        // WHY: The compose file keeps a fixed shape, so two line prefixes find the image without a YAML library:
        // a service starts at two spaces of indentation and names its image on one line at four spaces.
        var header = "  " + service + ":";
        var inService = false;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 2
                && line.StartsWith("  ", StringComparison.Ordinal)
                && line[2] != ' '
                && line[2] != '#')
            {
                inService = line == header;
                continue;
            }

            if (inService && line.StartsWith(ImageKey, StringComparison.Ordinal))
            {
                return line[ImageKey.Length..]
                    .Trim();
            }
        }

        throw new InvalidOperationException($"The compose file has no service {service} with an image.");
    }

    /// <summary>Returns the tag of an image reference, such as <c>18.7-bookworm</c>.</summary>
    public static string TagOf(
        string image
    ) => image[..image.IndexOf('@', StringComparison.Ordinal)]
        .Split(':')[^1];

    /// <summary>Returns the version an image tag starts with, such as 18.7 for <c>18.7-bookworm</c>.</summary>
    public static Version VersionOf(
        string image
    ) => Version.Parse(
        TagOf(image)
            .Split('-')[0]);

    /// <summary>Returns the test target an environment variable selects, or the default of the fixture.</summary>
    public static string TargetFrom(
        string variable,
        string defaultTarget
    ) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value
        ? value
        : defaultTarget;
}
