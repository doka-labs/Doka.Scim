using System.Data;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class ScimRootSearchSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimRootSearchSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RootFilterAcrossUsersAndGroups_CountsBothAndReturnsTheGroupFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var first = await lab.Search.SearchAsync([lab.Users, lab.Groups], cancellationToken);

        // Assert
        Assert.Equal(2, first.TotalResults);
        Assert.Equal(
            lab.Group.Id,
            Assert.Single(first.Resources)
                .Id);

        Assert.NotNull(first.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NextPositionOfTheRootFilter_ReturnsTheUserAndEnds(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var first = await lab.Search.SearchAsync([lab.Users, lab.Groups], cancellationToken);
        var position = first.Next
            ?? throw new InvalidOperationException("The arranged first page has no next position.");

        // Act
        var next = await lab.Search.SearchAsync(
            [lab.Users with { After = position }, lab.Groups with { After = position }],
            cancellationToken);

        // Assert
        Assert.Equal(
            lab.User.Id,
            Assert.Single(next.Resources)
                .Id);

        Assert.Null(next.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedByEmailValue_ReturnsTheUserWithTheLowerPrimaryEmailFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var sorted = await lab.ArrangeEmailSortAsync(cancellationToken);

        // Act
        var first = await lab.Search.SearchAsync([sorted.Users, sorted.Groups], cancellationToken);

        // Assert
        Assert.Equal(
            sorted.LowerPrimary,
            Assert.Single(first.Resources)
                .Id);

        Assert.NotNull(first.Next);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_NextPositionSortedByEmailValue_ReturnsTheUserWithTheHigherPrimaryEmail(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var sorted = await lab.ArrangeEmailSortAsync(cancellationToken);
        var first = await lab.Search.SearchAsync([sorted.Users, sorted.Groups], cancellationToken);
        var position = first.Next
            ?? throw new InvalidOperationException("The arranged first page has no next position.");

        // Act
        var next = await lab.Search.SearchAsync(
            [sorted.Users with { After = position }, sorted.Groups with { After = position }],
            cancellationToken);

        // Assert
        Assert.Equal(
            sorted.HigherPrimary,
            Assert.Single(next.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_VersionFilterWithAVariant_FindsOnlyTheUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        var variant = new string('a', 64);
        var version = ScimResourceVersion.Tag(
            variant,
            ScimResourceVersion.Token(lab.Subject, "User", lab.User.Id, lab.User.Revision));

        var versionRequest = lab.Users with
        {
            SortBy = "meta.version",
            Filter = ParseFilter("meta.version eq " + JsonSerializer.Serialize(version)),
            VersionVariant = variant,
        };

        var groupRequest = versionRequest with
        {
            ResourceType = lab.Groups.ResourceType,
            AllowedIds = [lab.Group.Id],
        };

        // Act
        var result = await lab.Search.SearchAsync([versionRequest, groupRequest], cancellationToken);

        // Assert
        Assert.Equal(1, result.TotalResults);
        Assert.Equal(
            lab.User.Id,
            Assert.Single(result.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_InsideARepeatableReadTransaction_CountsBothResources(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);

        // WHY: Repeatable read on SQL Server admits phantom rows, so the store refuses it for a search page there;
        // serializable is the host transaction that keeps the page stable on that engine.
        await using var stable = await lab.Db.Database.BeginTransactionAsync(
            lab.Db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer"
                ? IsolationLevel.Serializable
                : IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var consistent = await lab.Search.SearchAsync([lab.Users, lab.Groups], cancellationToken);

        // Assert
        Assert.Equal(2, consistent.TotalResults);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_CursorStateOfAnotherSource_ReturnsNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        await using var readerScope = await lab.SaveCursorStateAsync(cancellationToken);
        var reader = readerScope.ServiceProvider.GetRequiredService<IScimCursorStateStore>();

        // Act
        var state = await reader.ReadAsync(lab.Other, "reference", cancellationToken);

        // Assert
        Assert.Null(state);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReadAsync_CursorStateOfTheSavingSourceFromAnotherScope_ReturnsTheSavedBytes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        await using var readerScope = await lab.SaveCursorStateAsync(cancellationToken);
        var reader = readerScope.ServiceProvider.GetRequiredService<IScimCursorStateStore>();

        // Act
        var state = await reader.ReadAsync(lab.Subject, "reference", cancellationToken);

        // Assert
        Assert.Equal(new byte[] { 1, 2, 3 }, state);
    }

    [Theory]
    [DatabaseLines]
    public async Task ObserveAsync_RevisionsAcrossTwoScopes_ShareAudiencesUntilRestrictedAndGoStaleOnInvalidation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        await using var otherScope = lab.Provider.CreateAsyncScope();
        var firstFence = lab.Scope.ServiceProvider.GetRequiredService<IScimCursorAuthorization>();
        var secondFence = otherScope.ServiceProvider.GetRequiredService<IScimCursorAuthorization>();

        // Act
        // WHY: The cursor fence is a state sequence: both scopes observe the same revision, an expansion that
        // accepts the previous revision keeps the audience, a restriction and a return to the earlier revision
        // replace it, and an invalidation makes the last observation stale; each step depends on the one before.
        var initial = await Task.WhenAll(
            firstFence.ObserveAsync(lab.Subject, "users", "revision-a", _ => false, cancellationToken),
            secondFence.ObserveAsync(lab.Subject, "users", "revision-a", _ => false, cancellationToken));

        var expanded = await secondFence.ObserveAsync(
            lab.Subject,
            "users",
            "revision-b",
            old => old == "revision-a",
            cancellationToken);

        var restricted = await firstFence.ObserveAsync(
            lab.Subject,
            "users",
            "revision-c",
            _ => false,
            cancellationToken);

        var restored = await secondFence.ObserveAsync(
            lab.Subject,
            "users",
            "revision-a",
            _ => false,
            cancellationToken);

        await firstFence.InvalidateAsync(lab.Subject, cancellationToken);
        var current = await secondFence.IsCurrentAsync(lab.Subject, "users", restored, cancellationToken);

        // Assert
        Assert.Equal(initial[0], initial[1]);
        Assert.Equal(initial[0].Audience, expanded.Audience);
        Assert.NotEqual(expanded.Audience, restricted.Audience);
        Assert.NotEqual(initial[0].Audience, restored.Audience);
        Assert.False(current);
    }

    [Theory]
    [DatabaseLines]
    public async Task ObserveAsync_SecondInstanceWithItsOwnServices_SharesTheAudienceAndEndsItForTheFirst(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        await using var secondInstance = lab.BuildInstance();
        await using var secondScope = secondInstance.CreateAsyncScope();
        var first = lab.Scope.ServiceProvider.GetRequiredService<IScimCursorAuthorization>();
        var second = secondScope.ServiceProvider.GetRequiredService<IScimCursorAuthorization>();
        var issued = await first.ObserveAsync(lab.Subject, "users", "revision-a", _ => false, cancellationToken);

        // Act
        var observed = await second.ObserveAsync(lab.Subject, "users", "revision-a", _ => false, cancellationToken);
        await second.InvalidateAsync(lab.Subject, cancellationToken);
        var current = await first.IsCurrentAsync(lab.Subject, "users", issued, cancellationToken);

        // Assert
        Assert.Equal(issued, observed);
        Assert.False(current);
    }

    [Theory]
    [DatabaseLines]
    public async Task ObserveAsync_InstanceStartedAfterTheFirstStopped_KeepsTheAudience(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await CreateLabAsync(databaseLevel, efLevel, cancellationToken);
        ScimCursorAuthorizationStamp issued;
        await using (var stopped = lab.BuildInstance())
        {
            await using var stoppedScope = stopped.CreateAsyncScope();
            issued = await stoppedScope
                .ServiceProvider
                .GetRequiredService<IScimCursorAuthorization>()
                .ObserveAsync(lab.Subject, "users", "revision-a", _ => false, cancellationToken);
        }

        await using var started = lab.BuildInstance();
        await using var startedScope = started.CreateAsyncScope();

        // Act
        var observed = await startedScope
            .ServiceProvider
            .GetRequiredService<IScimCursorAuthorization>()
            .ObserveAsync(lab.Subject, "users", "revision-a", _ => false, cancellationToken);

        // Assert
        Assert.Equal(issued, observed);
    }

    private static ScimFilter ParseFilter(
        string expression
    ) => ScimFilterParser.TryParse(expression, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The arranged filter does not parse.");

    private async Task<RootSearchLab> CreateLabAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    )
    {
        var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lab = new RootSearchLab(database);
        try
        {
            await lab.StartAsync(cancellationToken);
            return lab;
        }
        catch
        {
            await lab.DisposeAsync();
            throw;
        }
    }

    /// <summary>The two email-sorted requests and the ids in their expected order.</summary>
    private sealed record EmailSort(
        ScimIdentitySearchRequest Users,
        ScimIdentitySearchRequest Groups,
        string LowerPrimary,
        string HigherPrimary
    );

    /// <summary>A store with one visible user, one visible group and one group of another source.</summary>
    private sealed class RootSearchLab : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private ScimStoredResource? _group;
        private ServiceProvider? _provider;
        private AsyncServiceScope? _scope;
        private ScimStoredResource? _user;
        private ScimIdentitySearchRequest? _users;

        public RootSearchLab(
            ScimTestDatabase database
        )
        {
            _database = database;
        }

        internal ScimProvisioningScope Subject { get; } = new("tenant", "source", "client");

        internal ScimProvisioningScope Other { get; } = new("tenant", "another", "client");

        internal ServiceProvider Provider
            => _provider ?? throw new InvalidOperationException("The lab is not started.");

        internal AsyncServiceScope Scope => _scope ?? throw new InvalidOperationException("The lab is not started.");

        internal ScimSearchContext Db => Scope.ServiceProvider.GetRequiredService<ScimSearchContext>();

        internal IScimMultiResourceSearch Search
            => Scope.ServiceProvider.GetRequiredService<IScimMultiResourceSearch>();

        internal ScimStoredResource User => _user ?? throw new InvalidOperationException("The lab is not started.");

        internal ScimStoredResource Group => _group ?? throw new InvalidOperationException("The lab is not started.");

        internal ScimIdentitySearchRequest Users
            => _users ?? throw new InvalidOperationException("The lab is not started.");

        internal ScimIdentitySearchRequest Groups => Users with
        {
            ResourceType = ScimIdentityResourceTypes.Group,
            AllowedIds = [Group.Id],
        };

        public async ValueTask DisposeAsync()
        {
            if (_scope is { } scope)
            {
                await scope.DisposeAsync();
            }

            if (_provider is { } provider)
            {
                await provider.DisposeAsync();
            }

            await _database.DisposeAsync();
        }

        /// <summary>Builds the services of a further host instance on the same database.</summary>
        internal ServiceProvider BuildInstance()
        {
            var services = new ServiceCollection();
            var database = _database;

            // WHY: The options callback runs only while the provider built from these services is alive, and that
            // provider is disposed before the database.
            services.AddDbContext<ScimSearchContext>(options => database
                .UseHost(options)
                .UseScimStore("Root_"));

            services.AddScimResourceStore<ScimSearchContext>();

            return services.BuildServiceProvider();
        }

        internal async Task StartAsync(
            CancellationToken cancellationToken
        )
        {
            _provider = BuildInstance();
            _scope = _provider.CreateAsyncScope();
            await Db.Database.EnsureCreatedAsync(cancellationToken);
            var store = Scope.ServiceProvider.GetRequiredService<IScimResourceStore>();
            _user = await store.CreateUserAsync(
                Subject,
                new ScimUserCreate("alpha", null, "Zulu", true),
                cancellationToken);

            _group = await store.CreateGroupAsync(Subject, new ScimGroupCreate("Alpha"), cancellationToken);
            await store.CreateGroupAsync(Other, new ScimGroupCreate("Hidden"), cancellationToken);
            _users = new ScimIdentitySearchRequest(
                Subject,
                ScimIdentityResourceTypes.User,
                ParseFilter("meta.resourceType eq \"Group\" or active eq true"),
                "displayName",
                false,
                1,
                1,
                true,
                null,
                (_, _) => true,
                [_user.Id]);
        }

        /// <summary>Adds two users whose secondary and primary emails sort in opposite orders.</summary>
        internal async Task<EmailSort> ArrangeEmailSortAsync(
            CancellationToken cancellationToken
        )
        {
            var email = new string('x', 350);
            var higher = await AddUserWithEmailsAsync(
                "typed-y",
                "a@example.org",
                email + "y@example.org",
                cancellationToken);

            var lower = await AddUserWithEmailsAsync(
                "typed-x",
                "z@example.org",
                email + "x@example.org",
                cancellationToken);

            var users = Users with
            {
                SortBy = "emails.value",
                Filter = null,
                AllowedIds = [higher, lower],
            };

            var groups = Groups with
            {
                Filter = null,
                SortBy = "emails.value",
            };

            return new EmailSort(users, groups, lower, higher);
        }

        /// <summary>Saves a cursor state for the subject and opens the scope that reads it back.</summary>
        internal async Task<AsyncServiceScope> SaveCursorStateAsync(
            CancellationToken cancellationToken
        )
        {
            var references = Scope.ServiceProvider.GetRequiredService<IScimCursorStateStore>();
            await references.SaveAsync(
                Subject,
                "reference",
                [1, 2, 3],
                new DateTimeOffset(
                    2100,
                    1,
                    1,
                    0,
                    0,
                    0,
                    TimeSpan.Zero),
                cancellationToken);

            return Provider.CreateAsyncScope();
        }

        private async Task<string> AddUserWithEmailsAsync(
            string label,
            string secondary,
            string primary,
            CancellationToken cancellationToken
        )
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName = label,
                    emails = new[]
                    {
                        new
                        {
                            value = secondary,
                            primary = false,
                        },
                        new
                        {
                            value = primary,
                            primary = true,
                        },
                    },
                });

            var accounts = Scope.ServiceProvider.GetRequiredService<IScimResourceService>();
            var added = await accounts.CreateAsync(
                Subject,
                ScimIdentityResourceTypes.User,
                ScimResourceInputValidator.Parse(json, ScimIdentityResourceTypes.User),
                cancellationToken);

            return added
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The arranged user has no id.");
        }
    }
}
