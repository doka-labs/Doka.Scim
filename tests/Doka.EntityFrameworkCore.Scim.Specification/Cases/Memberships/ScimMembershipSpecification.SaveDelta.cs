using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimMembershipSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_MemberAdded_DerivesTheDeltaWithoutCheckingTheWholeInventory(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        var commands = new CommandTexts();
        await using var db = new DbContext(
            database
                .UseHost(new DbContextOptionsBuilder(), connection)
                .UseScimStore("Member_")
                .AddInterceptors(commands)
                .Options);

        var store = CreateStore(db);
        var user = await CreateAsync(store, ScimMembershipValues.User, new JsonObject { ["userName"] = "subject" });
        await CreateAsync(store, ScimMembershipValues.Group, Body("other", user));
        var group = await CreateAsync(store, ScimMembershipValues.Group, Body("group"));
        commands.Start();

        // Act
        await store.PatchAsync(
            Scope,
            ScimMembershipValues.Group,
            group,
            AddValueMember(user),
            null,
            TestCancellationToken);

        // Assert
        var sent = commands.Stop();
        Assert.Contains(sent, text => text.Contains("ScimGroupMembers", StringComparison.Ordinal));

        Assert.DoesNotContain(sent, ChecksEveryStoredEdgeForItsNodes);
    }

    // WHY: Without the edge changes of the save, Graph compares the whole instance and first proves that no stored
    // edge lacks a node: on MariaDB and MySQL with a Broken column, elsewhere with NOT EXISTS over both tables. A delta
    // derived from the save has no such check; only the prerequisite query reads the catalog with NOT EXISTS.
    private static bool ChecksEveryStoredEdgeForItsNodes(
        string text
    ) => text.Contains("`Broken`", StringComparison.Ordinal)
        || (text.Contains("ScimGroupMembers", StringComparison.Ordinal)
            && text.Contains("ScimResources", StringComparison.Ordinal)
            && text.Contains("NOT EXISTS", StringComparison.Ordinal)
            && !text.Contains("information_schema", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    ///     Records the texts of the database commands between <see cref="Start" /> and <see cref="Stop" />.
    /// </summary>
    private sealed class CommandTexts : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<string> _texts = new();
        private int _recording;

        internal void Start()
        {
            _texts.Clear();
            Volatile.Write(ref _recording, 1);
        }

        internal string[] Stop()
        {
            Volatile.Write(ref _recording, 0);

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            return _texts.ToArray();
        }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Volatile.Read(ref _recording) == 1)
            {
                _texts.Enqueue(result.CommandText);
            }

            return result;
        }
    }
}
