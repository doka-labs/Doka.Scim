using System.Buffers.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.KeyManagement;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    [Fact]
    public async Task List_CursorOfAReplacedKeyRingWhoseKeyTheHostKeeps_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var reply = await ContinueAfterRingReplacementAsync(false, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
    }

    [Fact]
    public async Task List_CursorOfAReplacedKeyRingWhoseKeyTheHostRevoked_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var reply = await ContinueAfterRingReplacementAsync(true, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    /// <summary>
    ///     Issues an inline cursor, replaces the key ring of the host, optionally lets the key manager of the host
    ///     report the issuing key as revoked, and continues with the cursor.
    /// </summary>
    private static async Task<SearchReply> ContinueAfterRingReplacementAsync(
        bool revoked,
        CancellationToken cancellationToken
    )
    {
        var ring = new ReplaceableRing();
        var keys = new RevokingKeyManager();
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                Protection = ring,
                ConfigureServices = services => services.AddSingleton<IKeyManager>(keys),
            },
            cancellationToken);

        await host.CreateUsersAsync(cancellationToken, "first", "second");
        var token = CursorOf(await host.PageAsync(KeysetQuery, "alice", cancellationToken), "nextCursor");
        ring.Replace();
        if (revoked)
        {
            keys.Revoked = KeyIdOf(token);
        }

        return await host.ReplyAsync(KeysetQuery + "&cursor=" + token, "alice", cancellationToken);
    }

    /// <summary>Reads the id of the key that protected an inline cursor from its key ring header.</summary>
    private static Guid KeyIdOf(
        string token
    ) => new(
        Base64Url
            .DecodeFromChars(token.AsSpan("dsc2.".Length))
            .AsSpan(4, 16));

    /// <summary>A key ring that a test replaces by a new one while the host runs.</summary>
    private sealed class ReplaceableRing : IDataProtectionProvider
    {
        private EphemeralDataProtectionProvider _current = new();

        public IDataProtector CreateProtector(
            string purpose
        ) => _current.CreateProtector(purpose);

        internal void Replace() => _current = new EphemeralDataProtectionProvider();
    }

    /// <summary>A key manager that reports one key as revoked once a test names it.</summary>
    private sealed class RevokingKeyManager : IKeyManager
    {
        internal Guid? Revoked { get; set; }

        public IKey CreateNewKey(
            DateTimeOffset activationDate,
            DateTimeOffset expirationDate
        ) => throw new NotSupportedException();

        public IReadOnlyCollection<IKey> GetAllKeys() => Revoked is { } id
            ? [new RevokedKey(id)]
            : [];

        public CancellationToken GetCacheExpirationToken() => CancellationToken.None;

        public void RevokeKey(
            Guid keyId,
            string? reason = null
        ) => throw new NotSupportedException();

        public void RevokeAllKeys(
            DateTimeOffset revocationDate,
            string? reason = null
        ) => throw new NotSupportedException();
    }

    private sealed class RevokedKey : IKey
    {
        internal RevokedKey(
            Guid keyId
        )
        {
            KeyId = keyId;
        }

        public DateTimeOffset ActivationDate => DateTimeOffset.MinValue;

        public DateTimeOffset CreationDate => DateTimeOffset.MinValue;

        public DateTimeOffset ExpirationDate => DateTimeOffset.MaxValue;

        public bool IsRevoked => true;

        public Guid KeyId { get; }

        public IAuthenticatedEncryptorDescriptor Descriptor => throw new NotSupportedException();

        public IAuthenticatedEncryptor CreateEncryptor() => throw new NotSupportedException();
    }
}
