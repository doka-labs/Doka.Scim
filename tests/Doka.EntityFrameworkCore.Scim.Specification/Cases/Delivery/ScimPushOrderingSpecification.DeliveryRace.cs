namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    /// <summary>
    /// Runs two units on the same delivery row: the first is held at its first write after its checks, the second
    /// starts while it is held, and the first resumes once the second waits for it or has finished.
    /// </summary>
    private sealed class DeliveryRace : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly ScimDecisionGate _gate;
        private readonly ScimCommandHold _hold;
        private readonly ScimAdapterHost _host;

        private DeliveryRace(
            ScimAdapterHost host,
            ScimDecisionGate gate,
            ScimCommandHold hold,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _gate = gate;
            _hold = hold;
            _cancellationToken = cancellationToken;
            Arrangement = host.CreateScope();
        }

        /// <summary>Gets the scope that arranges the row and observes the outcome.</summary>
        internal AsyncServiceScope Arrangement { get; }

        public async ValueTask DisposeAsync()
        {
            await Arrangement.DisposeAsync();
            await _host.DisposeAsync();
        }

        /// <summary>Starts a race whose first unit is held at its first update of a delivery row.</summary>
        internal static Task<DeliveryRace> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        ) => StartAsync(database, "UPDATE", "ScimSecurityEventDeliveries", cancellationToken);

        /// <summary>Starts a race whose first unit is held at its first statement of the kind on the table.</summary>
        internal static async Task<DeliveryRace> StartAsync(
            ScimTestDatabase database,
            string statement,
            string table,
            CancellationToken cancellationToken
        )
        {
            var gate = new ScimDecisionGate();
            var hold = new ScimCommandHold(
                command => ScimDecisionGate.IsStatement(command, statement, table) && !IsNumbering(command),
                gate,
                ScimDecisionGate.HasLockingReads(database));

            var host = await ScimAdapterHost.StartAsync(
                database,
                _ => { },
                options => options.AddInterceptors(gate, hold),
                cancellationToken);

            return new DeliveryRace(host, gate, hold, cancellationToken);
        }

        // WHY: A push worker numbers the feed in a unit of its own before its lease; that update is not the decision
        // under test.
        private static bool IsNumbering(
            string command
        )
        {
            var statements = command
                .Split(';')
                .Select(part => part.Trim())
                .Where(part => part.Length != 0
                    && !part.StartsWith("SET AUTOCOMMIT", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            return statements.Length == 1
                && statements[0]
                    .StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
                && statements[0]
                    .Contains("DispatchOrder", StringComparison.Ordinal);
        }

        /// <summary>Runs both units, each in its own scope, and returns their results.</summary>
        internal async Task<(TFirst First, TSecond Second)> RunAsync<TFirst, TSecond>(
            Func<IServiceProvider, Task<TFirst>> first,
            Func<IServiceProvider, Task<TSecond>> second
        )
        {
            await using var firstScope = _host.CreateScope();
            await using var secondScope = _host.CreateScope();
            _hold.Start();
            var leading = first(firstScope.ServiceProvider);
            await Task
                .WhenAny(_hold.Holding, leading)
                .WaitAsync(_cancellationToken);

            if (!_hold.Holding.IsCompleted)
            {
                await leading;
                throw new InvalidOperationException("The first unit ended before its held statement.");
            }

            var racing = second(secondScope.ServiceProvider);
            await ScimLockWait.BlockedOrDoneAsync(
                Arrangement.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
                racing,
                _cancellationToken);

            _gate.Reach();

            return (await leading, await racing);
        }
    }
}
