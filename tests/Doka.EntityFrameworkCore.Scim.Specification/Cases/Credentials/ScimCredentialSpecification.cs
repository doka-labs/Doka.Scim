using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimCredentialSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Password = "not-a-live-credential-123";

    protected ScimCredentialSpecification(
        TServer server
    ) : base(server) { }

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    private static ScimResourceTypeDefinition UserType => ScimIdentityResourceTypes.User;

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_PasswordWithoutWriteAccess_Returns403WithoutDerivation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => rig.Service.CreateAsync(
            ScimCredentialValues.OktaScope.WithWritePolicy((_, field) => field != "password"),
            UserType,
            Body(Password),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(0, rig.Crypto.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EmptyPassword_Returns400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);

        // Act
        var error = await Record.ExceptionAsync(() => rig.Service.CreateAsync(
            ScimCredentialValues.OktaScope,
            UserType,
            Body(""),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_PasswordAfterRefusedAttempts_ReturnsNoPasswordAndDerivesOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.ArrangeAsync(CredentialStage.Refused);

        // Act
        var saved = await rig.Service.CreateAsync(
            ScimCredentialValues.OktaScope,
            UserType,
            Body(Password),
            TestCancellationToken);

        // Assert
        Assert.DoesNotContain(Password, saved.Resource.GetRawText(), StringComparison.Ordinal);
        Assert.False(saved.Resource.TryGetProperty("password", out _));
        Assert.Equal(1, rig.Crypto.Calls);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_Password_StoresAnArgon2idVerifierAndKeepsThePasswordOutOfRowsAndJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.ArrangeAsync(CredentialStage.Refused);

        // Act
        await rig.Service.CreateAsync(ScimCredentialValues.OktaScope, UserType, Body(Password), TestCancellationToken);

        // Assert
        var stored = await rig
            .Db
            .Set<ScimUser>()
            .AsNoTracking()
            .SingleAsync(TestCancellationToken);

        var verifier = stored.PasswordVerifier;
        Assert.NotNull(verifier);
        Assert.Equal(
            (19456, 2, 1, 16, 32),
            (verifier.MemoryKiB, verifier.Iterations, verifier.Lanes, verifier.Salt.Length, verifier.Tag.Length));

        Assert.DoesNotContain(Password, JsonSerializer.Serialize(verifier), StringComparison.Ordinal);
        Assert.DoesNotContain(
            await rig
                .Db
                .Set<ScimAttributeRecord>()
                .ToListAsync(TestCancellationToken),
            row => row.AttributePath == "password");

        Assert.All(
            await rig
                .Db
                .Set<ScimJournalEntry>()
                .ToListAsync(TestCancellationToken),
            row => Assert.DoesNotContain(Password, row.ChangedAttributes, StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_WithoutAPassword_KeepsTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.ArrangeAsync(CredentialStage.Created);

        // Act
        var absent = await rig.Service.ReplaceAsync(
            ScimCredentialValues.OktaScope,
            UserType,
            rig.Id,
            Body(null),
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(rig.Revision, absent.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_UserOfAnotherSource_ReturnsNull(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.ArrangeAsync(CredentialStage.ReplacedWithoutPassword);

        // Act
        var read = await rig.Service.GetAsync(
            ScimCredentialValues.CredentialRig.Other,
            UserType,
            rig.Id,
            TestCancellationToken);

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_SamePasswordInAnotherSource_StoresAnotherSalt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.ArrangeAsync(CredentialStage.ReplacedWithoutPassword);

        // Act
        await rig.Service.CreateAsync(
            ScimCredentialValues.CredentialRig.Other,
            UserType,
            Body(Password),
            TestCancellationToken);

        // Assert
        var salts = (await rig
                .Db
                .Set<ScimUser>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken))
            .Select(row => row.PasswordVerifier?.Salt)
            .ToArray();

        Assert.Equal(2, salts.Length);
        Assert.NotEqual(salts[0], salts[1]);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_RemovePassword_RaisesTheRevisionAndClearsOnlyThatVerifier(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await rig.ArrangeAsync(CredentialStage.OtherCreated);
        var patch = ScimPatchParser.Parse(
            ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
                + """{"op":"remove","path":"password"}]}"""u8).ToArray(),
            UserType);

        // Act
        var removed = await rig.Service.PatchAsync(
            ScimCredentialValues.OktaScope,
            UserType,
            rig.Id,
            patch,
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(2, removed.Revision);
        var after = await rig
            .Db
            .Set<ScimUser>()
            .AsNoTracking()
            .ToListAsync(TestCancellationToken);

        Assert.Single(after, row => row.PasswordVerifier is null);
        Assert.Single(after, row => row.PasswordVerifier is not null);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchOrReplaceAsync_GrantRevokedDuringTheDerivation_Returns403(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel, revokeOnDerive: true);
        var original = await rig.Service.CreateAsync(
            ScimCredentialValues.OktaScope,
            UserType,
            Body(null),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => rig.UpdatePasswordAsync(IdOf(original), patch));

        // Assert
        Assert.False(rig.Permitted);
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task PatchOrReplaceAsync_GrantRevokedDuringTheDerivation_StoresNoVerifierAndKeepsRevisionAndJournal(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel, revokeOnDerive: true);
        var original = await rig.Service.CreateAsync(
            ScimCredentialValues.OktaScope,
            UserType,
            Body(null),
            TestCancellationToken);

        // Act
        _ = await Record.ExceptionAsync(() => rig.UpdatePasswordAsync(IdOf(original), patch));

        // Assert
        await using var read = new DbContext(rig.Options);
        Assert.Null(
            (await read
                .Set<ScimUser>()
                .SingleAsync(TestCancellationToken)).PasswordVerifier);

        Assert.Equal(
            original.Revision,
            (await read
                .Set<ScimResourceRecord>()
                .SingleAsync(TestCancellationToken)).Revision);

        Assert.Single(
            await read
                .Set<ScimJournalEntry>()
                .ToListAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_MappingThatChangesTheApprovedVerifierTag_ThrowsAndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await CredentialRig.StartAsync(Server, databaseLevel, efLevel);
        await using var db = new DbContext(rig.Options);
        var service = new EfScimStore<DbContext>(
            db,
            new ScimUserNamePreparation(),
            TimeProvider.System,
            [new TamperMapping()],
            credentials: rig.Processor);

        // Act
        var error = await Record.ExceptionAsync(() => service.CreateAsync(
            ScimCredentialValues.OktaScope,
            UserType,
            Body("a long test password"),
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var read = new DbContext(rig.Options);
        Assert.Empty(
            await read
                .Set<ScimJournalEntry>()
                .ToListAsync(TestCancellationToken));

        Assert.Empty(
            await read
                .Set<ScimUser>()
                .ToListAsync(TestCancellationToken));
    }

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The user has no id.");

    private static ScimResourceInput Body(
        string? password
    )
    {
        var fields = new Dictionary<string, object>
        {
            ["schemas"] = new[] { UserType.BaseSchema.Id },
            ["userName"] = "Example",
        };

        if (password is not null)
        {
            fields.Add("password", password);
        }

        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(fields), UserType);
    }

    private sealed class TamperMapping : IScimCreateMapping<DbContext>
    {
        public Task StageAsync(
            DbContext context,
            ScimProvisioningScope scope,
            ScimStoredResource resource,
            CancellationToken cancellationToken
        )
        {
            var verifier = context
                    .ChangeTracker
                    .Entries<ScimUser>()
                    .Single()
                    .Entity
                    .PasswordVerifier
                ?? throw new InvalidOperationException("The staged user has no verifier.");

            verifier.Tag[0] ^= 0xFF;

            return Task.CompletedTask;
        }
    }

    private sealed class HostPolicy : IScimPasswordAssignmentPolicy
    {
        internal List<string[]> Contexts { get; } = [];

        public bool Allows(
            ScimProvisioningScope scope,
            ReadOnlySpan<byte> prepared,
            IReadOnlyList<string> context
        )
        {
            Contexts.Add(context.ToArray());

            return !context.Contains(Encoding.UTF8.GetString(prepared), StringComparer.Ordinal);
        }
    }

    private sealed class RecordingAdapter : IScimPasswordCryptography
    {
        private readonly Action? _onDerive;

        public RecordingAdapter(
            Action? onDerive = null
        )
        {
            _onDerive = onDerive;
        }

        internal int Calls { get; private set; }

        public void Derive(
            ReadOnlySpan<byte> password,
            ReadOnlySpan<byte> salt,
            int memoryKiB,
            int iterations,
            int lanes,
            Span<byte> tag
        )
        {
            Calls++;
            _onDerive?.Invoke();
            SHA256.HashData(password, tag);
        }
    }
}
