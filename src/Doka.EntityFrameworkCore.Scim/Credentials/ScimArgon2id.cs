namespace Doka.EntityFrameworkCore.Scim;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]

// WHY: Argon2id is the algorithm's published spelling in RFC 9106.
// ReSharper disable once InconsistentNaming
internal sealed class ScimArgon2id : IScimPasswordCryptography
{
    public void Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        int memoryKiB,
        int iterations,
        int lanes,
        Span<byte> tag
    ) => Generate(
        password,
        salt,
        memoryKiB,
        iterations,
        lanes,
        tag,
        [],
        []);

    internal static void Generate(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        int memoryKiB,
        int iterations,
        int lanes,
        Span<byte> tag,
        ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> additional
    )
    {
        var input = password.ToArray();
        var result = new byte[tag.Length];

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        byte[] saltCopy = salt.ToArray(), secretCopy = secret.ToArray(), additionalCopy = additional.ToArray();
        var builder = new Argon2Parameters.Builder(Argon2Parameters.Argon2id);
        Argon2Parameters? parameters = null;
        try
        {
            builder
                .WithVersion(Argon2Parameters.Version13)
                .WithMemoryAsKB(memoryKiB)
                .WithIterations(iterations)
                .WithParallelism(lanes)
                .WithSalt(saltCopy)
                .WithSecret(secretCopy)
                .WithAdditional(additionalCopy);

            parameters = builder.Build();
            var generator = new Argon2BytesGenerator();
            generator.Init(parameters);
            generator.GenerateBytes(input, result);
            result.CopyTo(tag);
        }
        finally
        {
            parameters?.Clear();
            builder.Clear();
            CryptographicOperations.ZeroMemory(input);
            CryptographicOperations.ZeroMemory(result);
            CryptographicOperations.ZeroMemory(saltCopy);
            CryptographicOperations.ZeroMemory(secretCopy);
            CryptographicOperations.ZeroMemory(additionalCopy);
        }
    }
}
