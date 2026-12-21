namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

public sealed class ScimArgon2IdTests
{
    [Fact]
    public void Generate_Rfc9106Section53VectorWithSecretAndAssociatedData_ProducesTheRfcTag()
    {
        // Arrange
        var tag = new byte[32];

        // Act
        ScimArgon2id.Generate(
            Enumerable
                .Repeat((byte)1, 32)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            Enumerable
                .Repeat((byte)2, 16)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            32,
            3,
            4,
            tag,
            Enumerable
                .Repeat((byte)3, 8)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            Enumerable
                .Repeat((byte)4, 12)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        // Assert
        Assert.Equal(Convert.FromHexString("0D640DF58D78766C08C037A34A8B53C9D01EF0452D75B65EB52520E96B01E659"), tag);
    }

    [Fact]
    public void Derive_DefaultBindingWithTheWriteProfile_MatchesTheIndependentLibargon2Result()
    {
        // Arrange
        var tag = new byte[32];

        // Act
        new ScimArgon2id().Derive(
            Enumerable
                .Repeat((byte)1, 32)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            Enumerable
                .Repeat((byte)2, 16)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            19456,
            2,
            1,
            tag);

        // Assert
        Assert.Equal(Convert.FromHexString("551D2B516A3D92963B2CD1E8FDC1725129E15824DFB6C8D9BB8A599FFCABFC1C"), tag);
    }
}
