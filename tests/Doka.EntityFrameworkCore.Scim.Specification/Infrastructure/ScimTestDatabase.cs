using System.Reflection;
using Xunit.Sdk;
using Xunit.v3;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// The isolated database of one test case. A server creates it empty and removes it on dispose; the cases reach
/// the engine only through this type, so the specification needs no provider package.
/// </summary>
public abstract class ScimTestDatabase : IAsyncDisposable
{
    /// <summary>
    /// Gets the engine family: <c>mariadb</c>, <c>mysql</c>, <c>postgres</c>, <c>sqlserver</c> or <c>sqlite</c>.
    /// </summary>
    public abstract string Engine { get; }

    /// <summary>Gets the connection string of this database.</summary>
    public abstract string ConnectionString { get; }

    /// <summary>Gets the tag of the server image, or an empty string for an engine without a server.</summary>
    public virtual string Tag => string.Empty;

    /// <summary>Gets the compatibility level of the database, or zero for an engine without such levels.</summary>
    public virtual int DatabaseLevel => 0;

    /// <summary>
    /// Gets the compatibility level Entity Framework generates SQL for, or zero for an engine without such levels.
    /// </summary>
    public virtual int EfLevel => 0;

    /// <summary>Gets the name of the Entity Framework provider the engine registers.</summary>
    public abstract string ProviderName { get; }

    /// <inheritdoc />
    public abstract ValueTask DisposeAsync();

    /// <summary>
    /// Registers the Entity Framework provider of the engine on this database, with UseScim() in its callback.
    /// </summary>

    // WHY: The registration methods keep the fluent shape of the provider extensions they wrap.
    // ReSharper disable once UnusedMethodReturnValue.Global
    public abstract DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder
    );

    /// <summary>
    /// Registers the Entity Framework provider of the engine, with UseScim() in its callback, on a connection the
    /// caller owns.
    /// </summary>

    // WHY: The registration methods keep the fluent shape of the provider extensions they wrap.
    // ReSharper disable once UnusedMethodReturnValue.Global
    public abstract DbContextOptionsBuilder UseHost(
        DbContextOptionsBuilder builder,
        DbConnection connection
    );

    /// <summary>Registers the SCIM adapter of the engine on this database.</summary>

    // WHY: The registration methods keep the fluent shape of the provider extensions they wrap.
    // ReSharper disable once UnusedMethodReturnValue.Global
    public abstract DbContextOptionsBuilder UseScim(
        DbContextOptionsBuilder builder,
        string tablePrefix = ""
    );

    /// <summary>Registers the SafeMigrations adapter of the engine next to the already registered provider.</summary>

    // WHY: The registration methods keep the fluent shape of the provider extensions they wrap.
    // ReSharper disable once UnusedMethodReturnValue.Global
    public abstract DbContextOptionsBuilder UseSafeMigrations(
        DbContextOptionsBuilder builder
    );

    /// <summary>
    /// Creates a closed connection to this database with the settings the SCIM adapter expects from a host.
    /// </summary>
    public abstract DbConnection CreateScimConnection();

    /// <summary>Registers the SCIM adapter of the engine on a connection the caller owns.</summary>
    public abstract DbContextOptionsBuilder UseScimConnection(
        DbContextOptionsBuilder builder,
        DbConnection connection,
        string tablePrefix = ""
    );

    /// <summary>Returns whether the engine rejected a write because a referenced row is missing.</summary>
    public abstract bool IsForeignKeyViolation(
        Exception exception
    );

    /// <summary>Returns whether the engine rejected a write because a unique value already exists.</summary>
    public abstract bool IsUniqueViolation(
        Exception exception
    );

    /// <summary>
    /// Returns whether the engine aborted a statement because of a deadlock or because the wait for a lock expired.
    /// </summary>
    public abstract bool IsLockFailure(
        Exception exception
    );

    /// <summary>Writes a table or column name the way the engine quotes identifiers in SQL.</summary>
    public abstract string QuoteIdentifier(
        string name
    );

    /// <summary>Tells whether a generated statement lets the engine cut the result to a row count.</summary>
    public abstract bool LimitsRows(
        string sql
    );

    /// <summary>Makes the engine fail every later statement that updates one column of one table.</summary>
    public abstract Task RejectUpdatesAsync(
        string table,
        string column,
        string message,
        CancellationToken cancellationToken
    );

    /// <summary>Lists the names of the tables that exist in this database.</summary>
    public abstract Task<IReadOnlyList<string>> ListTablesAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Lists the foreign key columns of a table, each with the table and the column it references.</summary>
    public abstract Task<IReadOnlyList<(string Column, string ReferencedTable, string ReferencedColumn)>>
        ListForeignKeysAsync(
            string table,
            CancellationToken cancellationToken
        );

    /// <summary>Runs one statement on a connection of its own.</summary>
    protected async Task ExecuteAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var connection = CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the text columns of every row of a catalog query on a connection of its own; a table name is bound to
    /// the parameter <c>@table</c>.
    /// </summary>
    protected async Task<IReadOnlyList<string[]>> ReadAsync(
        string sql,
        string? table,
        CancellationToken cancellationToken
    )
    {
        await using var connection = CreateScimConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (table is not null)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@table";
            parameter.Value = table;
            command.Parameters.Add(parameter);
        }

        List<string[]> rows = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new string[reader.FieldCount];
            for (var index = 0; index < row.Length; index++)
            {
                row[index] = reader.GetString(index);
            }

            rows.Add(row);
        }

        return rows;
    }
}

/// <summary>
/// Creates one empty database per test case. A test application registers its implementation as assembly fixture,
/// so one server serves the whole test assembly.
/// </summary>
public interface IScimDatabaseServer
{
    /// <summary>
    /// Gets the theory rows of every database case: the database compatibility level and the level Entity Framework
    /// generates SQL for. Engines without such levels run each case once with zero for both.
    /// </summary>
    static virtual IEnumerable<TheoryDataRow<int, int>> Lines => [new(0, 0)];

    /// <summary>Creates the empty database of one test case.</summary>
    /// <remarks>
    /// A server may hand out a database an earlier case of the same test class left with the same tables, emptied;
    /// creating those tables again then changes nothing.
    /// </remarks>
    Task<ScimTestDatabase> CreateAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Creates a database without any table, for a case that builds its schema without a context, for example
    /// from a migration script.
    /// </summary>
    Task<ScimTestDatabase> CreateFreshAsync(
        int databaseLevel,
        int efLevel,
        CancellationToken cancellationToken
    ) => CreateAsync(databaseLevel, efLevel, cancellationToken);
}

/// <summary>
/// Marks a server whose engine keeps several write transactions open at the same time and offers read committed
/// isolation.
/// </summary>
public interface IScimConcurrentWriteServer : IScimDatabaseServer;

/// <summary>Base of the database cases that are the same for every engine.</summary>
/// <typeparam name="TServer">The server of the test application; it supplies the theory rows of the cases.</typeparam>
public abstract class ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimDatabaseSpecification(
        TServer server
    )
    {
        Server = server;
    }

    protected TServer Server { get; }
}

/// <summary>
/// Supplies the theory rows of the server to a database case: the database compatibility level and the level Entity
/// Framework generates SQL for, followed by the values of the case itself. Several attributes on one case give one
/// row per server line and attribute.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class DatabaseLinesAttribute : DataAttribute
{
    private readonly object?[] _values;

    /// <summary>Declares a case that runs once per server line, with the given values after the two levels.</summary>
    public DatabaseLinesAttribute(
        params object?[] values
    )
    {
        _values = values;
    }

    /// <inheritdoc />
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(
        MethodInfo testMethod,
        DisposalTracker disposalTracker
    )
    {
        ArgumentNullException.ThrowIfNull(testMethod);

        // WHY: The server type is the type argument of the specification that declares the case; a static member
        // on the generic specification itself would exist once per server type and is not addressable by name.
        for (var type = testMethod.ReflectedType ?? testMethod.DeclaringType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(ScimDatabaseSpecification<>))
            {
                var read = Assert
                    .IsType<MethodInfo>(
                        typeof(DatabaseLinesAttribute).GetMethod(
                            nameof(Read),
                            BindingFlags.NonPublic | BindingFlags.Static),
                        exactMatch: false)
                    .MakeGenericMethod(type.GenericTypeArguments[0]);

                return new ValueTask<IReadOnlyCollection<ITheoryDataRow>>(
                    (IReadOnlyCollection<ITheoryDataRow>)Assert.IsType<object>(
                        read.Invoke(null, [_values]),
                        exactMatch: false));
            }
        }

        throw new InvalidOperationException(
            $"{testMethod.DeclaringType} does not derive from the database specification.");
    }

    /// <inheritdoc />
    public override bool SupportsDiscoveryEnumeration() => true;

    private static ITheoryDataRow[] Read<TServer>(
        object?[] values
    )
        where TServer : IScimDatabaseServer => TServer
        .Lines
        .Select(ITheoryDataRow (line) => new TheoryDataRow([line.Data.Item1, line.Data.Item2, .. values]))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
