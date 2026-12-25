using Doka.AspNetCore.Scim;
using Doka.Scim.Protocol.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The custody of index key envelopes: a new key is staged only inside a create session and cleared after the
/// protection borrowed it, an envelope opens and rewraps only with a valid protection, and concurrent or tampered
/// rewraps never replace the durable envelope with a wrong one.
/// </summary>
public abstract partial class ScimIndexKeyEnvelopeSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimIndexKeyEnvelopeSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task Model_IndexKeyEnvelopes_UseThePrefixedTable(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await using var setup = new DbContext(custody.Options);

        // Act
        var table = setup
            .Model
            .FindEntityType(typeof(ScimIndexKeyEnvelope))
            ?.GetTableName();

        // Assert
        Assert.Equal("Keys_ScimIndexKeyEnvelopes", table);
    }

    [Theory]
    [DatabaseLines]
    public async Task StageNew_OutsideACreateSession_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await using var setup = new DbContext(custody.Options);

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable AccessToDisposedClosure
        var failure = Record.Exception(() => ScimIndexKeyEnvelopes.StageNew(
            setup,
            custody.Custody,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            32));

        // ReSharper restore AccessToDisposedClosure

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task StageNew_RolledBackCreation_ClearsTheBorrowedKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        var observed = new ObservedProtection(custody.Custody);

        // Act
        await custody.CreateAsync(observed, false);

        // Assert
        Assert.True(observed.InputCleared);
    }

    [Theory]
    [DatabaseLines("throw")]
    [DatabaseLines("copy")]
    [DatabaseLines("alias")]
    [DatabaseLines("wrong-key")]
    public async Task StageNew_ProtectionThatFailsOrKeepsTheKey_ThrowsAndClearsTheBorrowedKey(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        var invalid = new ObservedProtection(custody.Custody, mode);

        // Act
        var failure = await Record.ExceptionAsync(() => custody.CreateAsync(invalid, true));

        // Assert
        Assert.IsType<CryptographicException>(failure, exactMatch: false);
        Assert.True(invalid.InputCleared);
    }

    [Theory]
    [DatabaseLines]
    public async Task OpenAsync_WithoutACommittedEnvelope_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeFailedCreationsAsync();
        await using var read = new DbContext(custody.Options);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.OpenAsync(
            read,
            custody.Custody,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task StageNew_CommittedCreation_ClearsTheBorrowedKeyAndDrawsAFreshOne(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        var rolledBack = new ObservedProtection(custody.Custody);
        await custody.CreateAsync(rolledBack, false);
        var committed = new ObservedProtection(custody.Custody);

        // Act
        await custody.CreateAsync(committed, true);

        // Assert
        Assert.True(committed.InputCleared);
        Assert.False(
            rolledBack
                .Fingerprint
                .AsSpan()
                .SequenceEqual(committed.Fingerprint));
    }

    [Theory]
    [DatabaseLines]
    public async Task StageNew_SecondCommittedEnvelopeOfTheBinding_ThrowsAnUpdateException(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();

        // Act
        var failure = await Record.ExceptionAsync(() => custody.CreateAsync(custody.Custody, true));

        // Assert
        Assert.IsType<DbUpdateException>(failure, exactMatch: false);
    }

    [Theory]
    [DatabaseLines]
    public async Task OpenAsync_CommittedEnvelope_ReturnsTheThirtyTwoByteKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var first = new DbContext(custody.Options);

        // Act
        var key = await ScimIndexKeyEnvelopes.OpenAsync(
            first,
            custody.Custody,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            cancellationToken);

        // Assert
        try
        {
            Assert.Equal(32, key.Length);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    [Theory]
    [DatabaseLines("empty-open")]
    [DatabaseLines("echo-envelope")]
    [DatabaseLines("copy-envelope")]
    public async Task OpenAsync_ProtectionReturningNoKeyOrTheEnvelope_ThrowsWithoutBorrowingAKey(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var first = new DbContext(custody.Options);
        var unopened = new ObservedProtection(custody.Custody, mode);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.OpenAsync(
            first,
            unopened,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            cancellationToken));

        // Assert
        Assert.IsType<CryptographicException>(failure, exactMatch: false);
        Assert.Empty(unopened.Fingerprint);
    }

    [Theory]
    [DatabaseLines("empty-open")]
    [DatabaseLines("echo-envelope")]
    [DatabaseLines("copy-envelope")]
    public async Task RewrapAsync_ProtectionReturningNoKeyOrTheEnvelope_ThrowsWithoutBorrowingAKey(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var first = new DbContext(custody.Options);
        var unopened = new ObservedProtection(custody.Custody, mode);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.RewrapAsync(
            first,
            unopened,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            1,
            cancellationToken));

        // Assert
        Assert.IsType<CryptographicException>(failure, exactMatch: false);
        Assert.Empty(unopened.Fingerprint);
    }

    [Theory]
    [DatabaseLines]
    public async Task RewrapAsync_ProtectionThatKeepsTheKey_ThrowsAndClearsTheBorrowedKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var first = new DbContext(custody.Options);
        var invalid = new ObservedProtection(custody.Custody, "copy");

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.RewrapAsync(
            first,
            invalid,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            1,
            cancellationToken));

        // Assert
        Assert.IsType<CryptographicException>(failure, exactMatch: false);
        Assert.True(invalid.InputCleared);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task RewrapAsync_RewrapThatExposesOrReplacesTheKey_ThrowsAndKeepsTheEnvelope(
        int databaseLevel,
        int efLevel,
        bool exposeKey
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var first = new DbContext(custody.Options);
        var previous = await first
            .Set<ScimIndexKeyEnvelope>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var replacement = new InvalidRewrap(custody.Custody, exposeKey);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.RewrapAsync(
            first,
            replacement,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            1,
            cancellationToken));

        // Assert
        Assert.IsType<CryptographicException>(failure, exactMatch: false);
        var retained = await first
            .Set<ScimIndexKeyEnvelope>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        Assert.Equal(previous.Envelope, retained.Envelope);
        Assert.Equal(previous.Revision, retained.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task RewrapAsync_InsideACallerTransaction_ReturnsTheNextRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var first = new DbContext(custody.Options);
        await using var transaction = await first.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var revision = await ScimIndexKeyEnvelopes.RewrapAsync(
            first,
            custody.Custody,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            1,
            cancellationToken);

        // Assert
        Assert.Equal(2, revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task RewrapAsync_TwoConcurrentRewraps_LetExactlyOneWin(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();

        // Act
        var both = await custody.RotateConcurrentlyAsync();

        // Assert
        Assert.Single(both, won => won);
    }

    [Theory]
    [DatabaseLines]
    public async Task RewrapAsync_ConcurrentWinner_StoresRevisionTwoThatOpensToTheSameKey(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        var key = await custody.ArrangeCommittedAsync();
        await custody.RotateConcurrentlyAsync();
        await using var reopened = new DbContext(custody.Options);

        // Act
        var plain = await ScimIndexKeyEnvelopes.OpenAsync(
            reopened,
            custody.Custody,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            cancellationToken);

        // Assert
        try
        {
            var durable = await reopened
                .Set<ScimIndexKeyEnvelope>()
                .AsNoTracking()
                .SingleAsync(cancellationToken);

            Assert.Equal(2, durable.Revision);
            Assert.False(key.SequenceEqual(durable.Envelope));
            Assert.True(CryptographicOperations.FixedTimeEquals(key, plain));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    [Theory]
    [DatabaseLines("source")]
    [DatabaseLines("tenant")]
    public async Task RewrapAsync_BindingOfAnotherSourceOrTenant_Throws(
        int databaseLevel,
        int efLevel,
        string scopeChange
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await custody.RotateConcurrentlyAsync();
        await using var reopened = new DbContext(custody.Options);
        var other = scopeChange == "source"
            ? ScimIndexKeyEnvelopeValues.KeyCustody.Binding with { Source = "other" }
            : ScimIndexKeyEnvelopeValues.KeyCustody.Binding with { Tenant = "other" };

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.RewrapAsync(
            reopened,
            custody.Custody,
            other,
            2,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_RevisionChangedOutsideTheCustody_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await custody.RotateConcurrentlyAsync();
        await using var unmanaged = new DbContext(custody.Options);
        var tracked = await unmanaged
            .Set<ScimIndexKeyEnvelope>()
            .SingleAsync(cancellationToken);

        tracked.Revision++;

        // Act
        var failure = await Record.ExceptionAsync(() => unmanaged.SaveChangesAsync(cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task RewrapAsync_TamperedEnvelope_ThrowsAndKeepsTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await custody.RotateConcurrentlyAsync();
        await using var reopened = new DbContext(custody.Options);
        var durable = await reopened
            .Set<ScimIndexKeyEnvelope>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var tampered = durable.Envelope.ToArray();
        tampered[^1] ^= 1;
        await reopened
            .Set<ScimIndexKeyEnvelope>()
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Envelope, tampered), cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.RewrapAsync(
            reopened,
            custody.Custody,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            2,
            cancellationToken));

        // Assert
        Assert.IsType<CryptographicException>(failure, exactMatch: false);
        Assert.Equal(
            2,
            await reopened
                .Set<ScimIndexKeyEnvelope>()
                .Select(row => row.Revision)
                .SingleAsync(cancellationToken));
    }

    /// <summary>
    /// The prefixed envelope tables and the data protection custody of the provider, with its key ring in a
    /// temporary directory the fixture deletes.
    /// </summary>
    private sealed class KeyCustody : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly ServiceProvider _host;
        private readonly DirectoryInfo _ring;

        private KeyCustody(
            DbContextOptions options,
            DirectoryInfo ring,
            ServiceProvider host,
            CancellationToken cancellationToken
        )
        {
            Options = options;
            _ring = ring;
            _host = host;
            _cancellationToken = cancellationToken;
            Custody = host.GetRequiredService<IScimIndexKeyProtection>();
        }

        internal DbContextOptions Options { get; }

        internal IScimIndexKeyProtection Custody { get; }

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            _ring.Delete(recursive: true);
        }

        internal static async Task<KeyCustody> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var options = database
                .UseHost(new DbContextOptionsBuilder())
                .UseScimStore("Keys_")
                .Options;

            var ring = Directory.CreateTempSubdirectory("scim-db-index-ring-");
            var services = new ServiceCollection();
            services.AddScimTestBudget();
            services
                .AddDataProtection()
                .PersistKeysToFileSystem(ring);

            services.AddScimProvider();
            var custody = new KeyCustody(options, ring, services.BuildServiceProvider(), cancellationToken);
            await using var setup = new DbContext(options);
            await setup
                .GetService<IRelationalDatabaseCreator>()
                .CreateTablesAsync(cancellationToken);

            return custody;
        }

        /// <summary>Stages a new envelope inside a create session and commits or rolls back its transaction.</summary>
        internal async Task CreateAsync(
            IScimIndexKeyProtection protection,
            bool commit
        )
        {
            await using var context = new DbContext(Options);
            await using var transaction = await context.Database.BeginTransactionAsync(_cancellationToken);
            var session = context.GetService<ScimCreateSession>();
            session.Start();
            session.Bind(transaction);
            try
            {
                ScimIndexKeyEnvelopes.StageNew(context, protection, ScimIndexKeyEnvelopeValues.KeyCustody.Binding, 32);
                session.AllowSave();
                await context.SaveChangesAsync(_cancellationToken);
                session.AllowTransactionEnd();
                if (commit)
                {
                    await transaction.CommitAsync(_cancellationToken);
                }
                else
                {
                    await transaction.RollbackAsync(_cancellationToken);
                }
            }
            finally
            {
                session.Finish();
            }
        }

        /// <summary>Rolls back one creation and lets every invalid protection fail its committed creation.</summary>
        internal async Task ArrangeFailedCreationsAsync()
        {
            await CreateAsync(new ObservedProtection(Custody), false);
            foreach (var mode in new[] { "throw", "copy", "alias", "wrong-key" })
            {
                var failure =
                    await Record.ExceptionAsync(() => CreateAsync(new ObservedProtection(Custody, mode), true));

                if (failure is not CryptographicException)
                {
                    throw new InvalidOperationException("An invalid protection committed its creation.", failure);
                }
            }
        }

        /// <summary>Commits one envelope and clears the key it opens to.</summary>
        internal async Task ArrangeCommittedEnvelopeAsync()
        {
            var key = await ArrangeCommittedAsync();
            CryptographicOperations.ZeroMemory(key);
        }

        /// <summary>Commits one envelope and returns its opened key; the caller clears it.</summary>
        internal async Task<byte[]> ArrangeCommittedAsync()
        {
            await CreateAsync(new ObservedProtection(Custody), true);
            await using var first = new DbContext(Options);

            return await ScimIndexKeyEnvelopes.OpenAsync(
                first,
                Custody,
                ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
                _cancellationToken);
        }

        /// <summary>
        /// Rewraps revision 1 twice at once through a protection whose unwrap waits for the other rewrap; returns
        /// whether each rewrap committed.
        /// </summary>
        internal async Task<bool[]> RotateConcurrentlyAsync()
        {
            using var rendezvous = new Barrier(2);
            var concurrent = new ConcurrentProtection(Custody, rendezvous, _cancellationToken);

            async Task<bool> RotateAsync()
            {
                await using var writer = new DbContext(Options);
                try
                {
                    await ScimIndexKeyEnvelopes.RewrapAsync(
                        writer,
                        concurrent,
                        ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
                        1,
                        _cancellationToken);

                    return true;
                }
                catch (DbUpdateConcurrencyException)
                {
                    return false;
                }
            }

            // WHY: A provider that completes its calls synchronously would run the first rewrap up to the
            // rendezvous before the second one starts; separate tasks let both reach it.
            return await Task.WhenAll(
                Task.Run(RotateAsync, _cancellationToken),
                Task.Run(RotateAsync, _cancellationToken));
        }
    }
}
