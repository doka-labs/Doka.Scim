namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdapterSpecification<TServer>
{
    private const int AvailableCharges = 3;

    [Theory]
    [DatabaseLines]
    public async Task ExchangeAsync_EightConcurrentCharges_EarnsOnlyTheAvailableCharges(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var ledger = host.Provider.GetRequiredService<IScimSearchRateStorage>();
        var disagreements = new ConcurrentBag<string?>();

        // Act
        var earned = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ => ledger.ExchangeAsync(
                    [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
                    records => Charge(records, disagreements),
                    cancellationToken))
                .ToArray());

        // Assert
        Assert.Equal(AvailableCharges, earned.Count(item => item));
        Assert.Empty(disagreements);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExchangeAsync_ExchangeThatThrows_ChargesNeitherBudget(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var ledger = host.Provider.GetRequiredService<IScimSearchRateStorage>();
        var disagreements = new ConcurrentBag<string?>();
        for (var charge = 0; charge < AvailableCharges; charge++)
        {
            await ledger.ExchangeAsync(
                [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
                records => Charge(records, disagreements),
                cancellationToken);
        }

        // Act
        var error = await Record.ExceptionAsync(async () => await ledger.ExchangeAsync<bool>(
            [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
            records =>
            {
                records[ScimAdapterValues.SharedBudget] = "lost";
                throw new InvalidOperationException("Abort before charging the second budget.");
            },
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.True(
            await ledger.ExchangeAsync(
                [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
                records => records[ScimAdapterValues.SharedBudget] == "3"
                    && records[ScimAdapterValues.ClientBudget] == "3",
                cancellationToken));
    }

    /// <summary>Charges both budgets once while both have a charge left; records budgets that disagree.</summary>
    private static bool Charge(
        IDictionary<string, string?> records,
        ConcurrentBag<string?> disagreements
    )
    {
        if (records[ScimAdapterValues.SharedBudget] != records[ScimAdapterValues.ClientBudget])
        {
            disagreements.Add(records[ScimAdapterValues.ClientBudget]);
        }

        var before = int.Parse(records[ScimAdapterValues.SharedBudget] ?? "0", CultureInfo.InvariantCulture);
        if (before == AvailableCharges)
        {
            return false;
        }

        records[ScimAdapterValues.SharedBudget] = records[ScimAdapterValues.ClientBudget] =
            (before + 1).ToString(CultureInfo.InvariantCulture);

        return true;
    }
}
