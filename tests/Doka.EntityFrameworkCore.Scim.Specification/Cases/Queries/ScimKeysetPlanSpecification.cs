namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Reads a page deep inside an inventory and checks in the execution plan of the engine that the page comes from the
/// index of its sort key.
/// </summary>
public abstract class ScimKeysetPlanSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const int Users = 600;
    private const int PageSize = 10;

    protected ScimKeysetPlanSpecification(
        TServer server
    ) : base(server) { }

    private static ScimProvisioningScope Scope => new("tenant", "plans", "client");
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    /// <summary>Gets the statement that refreshes the statistics of the planner, or null when it needs none.</summary>
    protected virtual string? Statistics => null;

    [Theory]
    [DatabaseLines("id", nameof(ScimResourceRecord.IdBucket))]
    [DatabaseLines("externalId", nameof(ScimResourceRecord.ExternalBucket))]
    [DatabaseLines("displayName", nameof(ScimResourceRecord.DisplayBucket))]
    [DatabaseLines("meta.created", nameof(ScimResourceRecord.CreatedUtcTicks))]
    [DatabaseLines("meta.lastModified", nameof(ScimResourceRecord.ModifiedUtcTicks))]
    public async Task SearchAsync_PageInsideTheInventory_ReadsThroughTheIndexOfTheSortKey(
        int databaseLevel,
        int efLevel,
        string sortBy,
        string column
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        var statements = new Statements();
        await using var provider = Build(database, statements);
        await SeedAsync(provider);
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlanContext>();
        var search = scope.ServiceProvider.GetRequiredService<IScimIdentitySearch>();
        var anchor = await search.SearchAsync(Request(sortBy, Users / 2, 1, null), TestCancellationToken);
        await db.Database.OpenConnectionAsync(TestCancellationToken);
        statements.Recorded.Clear();

        // Act
        var page = await search.SearchAsync(
            Request(sortBy, 1, PageSize, Assert.Single(anchor.Positions ?? [])),
            TestCancellationToken);

        // Assert
        Assert.Equal(PageSize, page.Resources.Count);
        var plans = new List<string>();
        foreach (var statement in statements.Recorded.ToArray())
        {
            await using var command = statement.CreateCommand(db.Database.GetDbConnection());
            plans.Add(await ExplainAsync(command, TestCancellationToken));
        }

        Assert.True(
            plans.Exists(plan => plan.Contains("InventoryDigest_" + column, StringComparison.Ordinal)),
            string.Join("\n\n", plans));

        Assert.All(plans, AssertBounded);
    }

    /// <summary>Returns the execution plan of a statement in the format of the engine.</summary>
    protected abstract Task<string> ExplainAsync(
        DbCommand command,
        CancellationToken cancellationToken
    );

    /// <summary>Asserts that a plan reads only a bounded part of the resources.</summary>
    /// <remarks>
    /// The other tables hold as few rows as the inventory of the test, so the planner may read them as a whole.
    /// </remarks>
    protected abstract void AssertBounded(
        string plan
    );

    /// <summary>Reads one text column of every row a command returns.</summary>
    protected static async Task<string> ReadTextAsync(
        DbCommand command,
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        var lines = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lines.Add(reader.GetString(ordinal));
        }

        return string.Join('\n', lines);
    }

    private static ServiceProvider Build(
        ScimTestDatabase database,
        Statements statements
    )
    {
        var services = new ServiceCollection();
        services.AddDbContext<PlanContext>(options =>
        {
            database.UseHost(options);
            options.AddInterceptors(statements);
        });

        services.AddScimResourceStore<PlanContext>("Plan_");

        return services.BuildServiceProvider();
    }

    private async Task SeedAsync(
        ServiceProvider provider
    )
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlanContext>();
        await db.Database.EnsureCreatedAsync(TestCancellationToken);
        var store = scope.ServiceProvider.GetRequiredService<IScimResourceStore>();
        for (var index = 0; index < Users; index++)
        {
            var suffix = index.ToString("D4", CultureInfo.InvariantCulture);
            await store.CreateUserAsync(
                Scope,
                new ScimUserCreate("user-" + suffix, "e" + suffix, "d" + suffix),
                TestCancellationToken);

            db.ChangeTracker.Clear();
        }

        if (Statistics is { } statement)
        {
            await db.Database.ExecuteSqlRawAsync(statement, TestCancellationToken);
        }
    }

    private static ScimIdentitySearchRequest Request(
        string sortBy,
        int startIndex,
        int count,
        ScimSearchPosition? after
    ) => new(
        Scope,
        ScimIdentityResourceTypes.User,
        null,
        sortBy,
        false,
        startIndex,
        count,
        false,
        after,
        (_, _) => true,
        null);

    private sealed class PlanContext : DbContext
    {
        public PlanContext(
            DbContextOptions<PlanContext> options
        ) : base(options) { }
    }

    /// <summary>One recorded statement with its parameters.</summary>
    private sealed record Statement(
        string Sql,
        IReadOnlyList<DbParameter> Parameters
    )
    {
        internal DbCommand CreateCommand(
            DbConnection connection
        )
        {
            var command = connection.CreateCommand();
            command.CommandText = Sql;
            foreach (var source in Parameters)
            {
                command.Parameters.Add(Copy(command, source));
            }

            return command;
        }

        // WHY: The type of a parameter decides whether the engine converts the column and so cannot use its index.
        // The providers of the engines with fixed column types copy it with the parameter; SQLite has none to copy.
        private static DbParameter Copy(
            DbCommand command,
            DbParameter source
        )
        {
            if (source is ICloneable typed)
            {
                return Assert.IsType<DbParameter>(typed.Clone(), exactMatch: false);
            }

            var parameter = command.CreateParameter();
            parameter.ParameterName = source.ParameterName;
            parameter.Value = source.Value;

            return parameter;
        }
    }

    /// <summary>Records the queries of the search.</summary>
    private sealed class Statements : DbCommandInterceptor
    {
        internal List<Statement> Recorded { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Recorded.Add(
                new Statement(
                    command.CommandText,
                    command
                        .Parameters
                        .Cast<DbParameter>()
                        .ToArray()));

            return new ValueTask<InterceptionResult<DbDataReader>>(result);
        }
    }
}
