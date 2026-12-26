using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Doka.Scim.Tests.Devices;

public sealed class ScimCertificateDirectoryTests
{
    public static TheoryData<string, string, bool> CommonNameVariantCases => new()
    {
        { $"  Straße{(char)0x00A0}  TEAM ", "strasse team", true },
        { $"A{(char)0x030A}", "å", true },
        { "가", "가", true },
        { $"a {(char)0x0301}", $"a{(char)0x0301}", false },
        { $"a{(char)0xFE00}b", "ab", true },
        { $"a{(char)0xE000}", $"a{(char)0xE000}", false },
        { "\U0001f600", "\U0001f600", false },
    };

    [Fact]
    public void Prepare_EveryScalar_MatchesIndependentUnicode32DirectoryDigest()
    {
        // Arrange
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> marker = stackalloc byte[1];

        // Act
        for (var scalar = 0; scalar <= 0x10ffff; scalar++)
        {
            if (!Rune.TryCreate(scalar, out var rune))
            {
                continue;
            }

            var value = ScimDirectoryPreparation.Instance.Prepare(rune.ToString());
            if (value is not null)
            {
                digest.AppendData(Encoding.UTF8.GetBytes(value));
            }

            marker[0] = value is null
                ? (byte)0xff
                : (byte)0;

            digest.AppendData(marker);
        }

        // Assert
        Assert.Equal(
            "F30D561C48BAE56F964BA444BD656DBE2A3C672C6F7F4166CC504306518DE1BC",
            Convert.ToHexString(digest.GetHashAndReset()));
    }

    [Theory]
    [MemberData(nameof(CommonNameVariantCases))]
    public void MatchesDistinguishedName_CommonNameVariant_FollowsStoredValuePreparation(
        string certificateName,
        string requested,
        bool expected
    )
    {
        // Arrange
        var builder = new X500DistinguishedNameBuilder();
        builder.AddCommonName(certificateName);

        // Act
        var matches = ScimCertificateSubjectName.MatchesDistinguishedName("CN=" + requested, builder.Build());

        // Assert
        Assert.Equal(expected, matches);
    }

    [Theory]
    [InlineData("STREET", "2.5.4.9")]
    [InlineData("L", "2.5.4.7")]
    [InlineData("ST", "2.5.4.8")]
    public void MatchesDistinguishedName_AddressDescriptor_MatchesItsObjectIdentifier(
        string descriptor,
        string identifier
    )
    {
        // Arrange
        var builder = new X500DistinguishedNameBuilder();
        builder.Add(identifier, "Harbor");

        // Act
        var matches = ScimCertificateSubjectName.MatchesDistinguishedName(descriptor + "=Harbor", builder.Build());

        // Assert
        Assert.True(matches);
    }

    [Fact]
    public void MatchesDistinguishedName_EveryRdnAndMultivaluedMemberGiven_ReturnsTrue()
    {
        // Arrange
        var name = CompanyRoomsControlName();

        // Act
        var matches = ScimCertificateSubjectName.MatchesDistinguishedName(
            @"OU=Rooms+CN=Control\2c West,O=company",
            name);

        // Assert
        Assert.True(matches);
    }

    [Fact]
    public void MatchesDistinguishedName_MultivaluedMemberMissing_ReturnsFalse()
    {
        // Arrange
        var name = CompanyRoomsControlName();

        // Act
        var matches = ScimCertificateSubjectName.MatchesDistinguishedName(@"CN=Control\, West,O=company", name);

        // Assert
        Assert.False(matches);
    }

    [Fact]
    public void MatchesDistinguishedName_RdnsInOtherOrder_ReturnsFalse()
    {
        // Arrange
        var name = CompanyRoomsControlName();

        // Act
        var matches = ScimCertificateSubjectName.MatchesDistinguishedName(
            @"O=Company,OU=Rooms+CN=Control\, West",
            name);

        // Assert
        Assert.False(matches);
    }

    private static X500DistinguishedName CompanyRoomsControlName()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.PushSequence();
        writer.PushSetOf();
        Pair("2.5.4.10", "Company");
        writer.PopSetOf();
        writer.PushSetOf();
        Pair("2.5.4.3", "Control, West");
        Pair("2.5.4.11", "Rooms");
        writer.PopSetOf();
        writer.PopSequence();

        return new X500DistinguishedName(writer.Encode());

        void Pair(
            string oid,
            string value
        )
        {
            writer.PushSequence();
            writer.WriteObjectIdentifier(oid);
            writer.WriteCharacterString(UniversalTagNumber.UTF8String, value);
            writer.PopSequence();
        }
    }
}
