using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimManagerDisplayVersionTests
{
    private static readonly string s_mixed = $"M<\u00f6>\t\"A\\B'\r\n{(char)0x007F}\U0001f600";

    private static readonly string s_combining = $"e{(char)0x0301}";

    private static readonly string s_variant = new('a', 64);

    public static TheoryData<string> Labels =>
    [
        "",
        "First Manager",
        s_mixed,
        s_combining,
        Padded(""),
        Padded("First Manager"),
        Padded(s_mixed),
        Padded(s_combining),
    ];

    [Theory]
    [MemberData(nameof(Labels))]
    public void ManagerDisplayJsonSuffix_AnyLabel_ContainsOnlyPrintableAscii(
        string label
    )
    {
        // Act
        var suffix = ScimResourceVersion.ManagerDisplayJsonSuffix(label);

        // Assert
        Assert.All(suffix, value => Assert.InRange(value, ' ', '~'));
    }

    [Theory]
    [MemberData(nameof(Labels))]
    public void ManagerDisplayJsonPrefix_FollowedByTheSuffix_ReproducesTheOriginalValidatorBytes(
        string label
    )
    {
        // Arrange
        var expected = ValidatorBytes(label);
        var suffix = ScimResourceVersion.ManagerDisplayJsonSuffix(label);

        // Act
        var prefix = ScimResourceVersion.ManagerDisplayJsonPrefix(s_variant);

        // Assert
        Assert.Equal(expected, Encoding.ASCII.GetBytes(prefix + suffix));
    }

    [Theory]
    [MemberData(nameof(Labels))]
    public void WithManagerDisplay_AnyLabel_HashesTheOriginalValidatorBytes(
        string label
    )
    {
        // Arrange
        var expected = ValidatorBytes(label);

        // Act
        var version = ScimResourceVersion.WithManagerDisplay(s_variant, label);

        // Assert
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expected)), version);
    }

    private static string Padded(
        string name
    ) => name + new string('x', 2048) + name;

    private static byte[] ValidatorBytes(
        string label
    ) => JsonSerializer.SerializeToUtf8Bytes(new[] { "manager-display-v1", s_variant, label });
}
