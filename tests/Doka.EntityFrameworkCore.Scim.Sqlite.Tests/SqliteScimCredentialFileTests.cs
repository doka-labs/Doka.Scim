using System.Text;

namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimCredentialFileTests : IDisposable
{
    private const string Password = "only-a-synthetic-storage-fixture";
    private const string Replacement = "replacement-synthetic-storage-fixture";
    private static readonly ScimResourceTypeDefinition s_user = ScimIdentityResourceTypes.User;
    private static readonly ScimProvisioningScope s_scope = new("tenant", "Okta source", "actor");
    private readonly ScimKdfCapacity _capacity = new();
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("scim-verifier-");
    private readonly DbContextOptions _options;
    private readonly ScimCredentialProcessor _processor;

    public SqliteScimCredentialFileTests()
    {
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = StoreFile,
            Pooling = false,
        }.ConnectionString;

        _options = new DbContextOptionsBuilder()
            .UseSqlite(connection, provider => provider.UseScim())
            .UseScimStore()
            .Options;

        _processor = new ScimCredentialProcessor(
            new ScimPasswordPreparation(),
            new HostPolicy(),
            new ScimArgon2id(),
            _capacity);
    }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private string StoreFile => Path.Combine(_directory.FullName, "store.db");

    public void Dispose()
    {
        _capacity.Dispose();
        _directory.Delete(recursive: true);
    }

    [Fact]
    public async Task CreateAsync_UserWithAPassword_ReturnsTheUserWithoutThePassword()
    {
        // Arrange
        await using var db = await CreateStoreContextAsync();
        var store = CreateStore(db);

        // Act
        var receipt = await store.CreateAsync(s_scope, s_user, Body(Password), TestCancellationToken);

        // Assert
        Assert.False(receipt.Resource.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task VerifyAsync_CommittedPasswordFromAReopenedStore_ReturnsTrue()
    {
        // Arrange
        await CreateUserWithPasswordAsync();
        var verifier = await ReadStoredVerifierAsync();

        // Act
        var verified = await _processor.VerifyAsync(s_scope, verifier, Password.AsMemory(), TestCancellationToken);

        // Assert
        Assert.True(verified);
    }

    [Fact]
    public async Task VerifyAsync_AnotherPasswordFromAReopenedStore_ReturnsFalse()
    {
        // Arrange
        await CreateUserWithPasswordAsync();
        var verifier = await ReadStoredVerifierAsync();

        // Act
        var verified = await _processor.VerifyAsync(
            s_scope,
            verifier,
            "another-synthetic-fixture".AsMemory(),
            TestCancellationToken);

        // Assert
        Assert.False(verified);
    }

    [Fact]
    public async Task CreateAsync_UserWithAPassword_WritesTheArgon2TagButNoPasswordLiteralToTheFile()
    {
        // Arrange
        await CreateUserWithPasswordAsync();
        var verifier = await ReadStoredVerifierAsync();

        // Act
        var stored = await File.ReadAllBytesAsync(StoreFile, TestCancellationToken);

        // Assert
        Assert.True(
            stored
                .AsSpan()
                .IndexOf(verifier.Tag)
            >= 0);

        Assert.True(
            stored
                .AsSpan()
                .IndexOf(Encoding.UTF8.GetBytes(Password))
            < 0);

        Assert.True(
            stored
                .AsSpan()
                .IndexOf(Encoding.Unicode.GetBytes(Password))
            < 0);
    }

    [Fact]
    public async Task ReplaceAsync_NewPasswordInAReopenedStore_ReturnsTheUserWithoutThePassword()
    {
        // Arrange
        var id = await CreateUserWithPasswordAsync();
        await using var reopened = new DbContext(_options);
        var writer = CreateStore(reopened);

        // Act
        var snapshot = await writer.ReplaceAsync(s_scope, s_user, id, Body(Replacement), null, TestCancellationToken);

        // Assert
        Assert.False(snapshot.Resource.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task GetAsync_AfterThePasswordWasReplaced_ReturnsTheUserWithoutThePassword()
    {
        // Arrange
        var id = await ReplacePasswordAsync();
        await using var reloaded = new DbContext(_options);
        var reader = CreateStore(reloaded);

        // Act
        var current = await reader.GetAsync(s_scope, s_user, id, TestCancellationToken);

        // Assert
        Assert.NotNull(current);
        Assert.False(current.Resource.TryGetProperty("password", out _));
    }

    [Theory]
    [InlineData(Replacement, true)]
    [InlineData(Password, false)]
    public async Task VerifyAsync_AfterThePasswordWasReplaced_AcceptsOnlyTheNewPassword(
        string candidate,
        bool accepted
    )
    {
        // Arrange
        await ReplacePasswordAsync();
        var updated = await ReadStoredVerifierAsync();

        // Act
        var verified = await _processor.VerifyAsync(s_scope, updated, candidate.AsMemory(), TestCancellationToken);

        // Assert
        Assert.Equal(accepted, verified);
    }

    private static ScimResourceInput Body(
        string? password
    )
    {
        var fields = new Dictionary<string, object>
        {
            ["schemas"] = new[] { s_user.BaseSchema.Id },
            ["userName"] = "Example",
        };

        if (password is not null)
        {
            fields.Add("password", password);
        }

        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(fields), s_user);
    }

    private EfScimStore<DbContext> CreateStore(
        DbContext db
    ) => new(db, new ScimUserNamePreparation(), TimeProvider.System, [], credentials: _processor);

    private async Task<DbContext> CreateStoreContextAsync()
    {
        var db = new DbContext(_options);
        await db.Database.EnsureCreatedAsync(TestCancellationToken);

        return db;
    }

    private async Task<string> CreateUserWithPasswordAsync()
    {
        await using var db = await CreateStoreContextAsync();
        var receipt = await CreateStore(db)
            .CreateAsync(s_scope, s_user, Body(Password), TestCancellationToken);

        return receipt
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The user has no id.");
    }

    private async Task<string> ReplacePasswordAsync()
    {
        var id = await CreateUserWithPasswordAsync();
        await using var reopened = new DbContext(_options);
        await CreateStore(reopened)
            .ReplaceAsync(s_scope, s_user, id, Body(Replacement), null, TestCancellationToken);

        return id;
    }

    private async Task<ScimPasswordVerifier> ReadStoredVerifierAsync()
    {
        await using var reopened = new DbContext(_options);
        var user = await reopened
            .Set<ScimUser>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        return user.PasswordVerifier ?? throw new InvalidOperationException("The user has no password verifier.");
    }

    private sealed class HostPolicy : IScimPasswordAssignmentPolicy
    {
        public bool Allows(
            ScimProvisioningScope scope,
            ReadOnlySpan<byte> prepared,
            IReadOnlyList<string> context
        ) => true;
    }
}
