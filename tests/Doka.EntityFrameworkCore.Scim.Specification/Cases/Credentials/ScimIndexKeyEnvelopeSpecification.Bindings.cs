namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimIndexKeyEnvelopeSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task RewrapAsync_RolledBackCallerTransaction_KeepsRevisionOneAndTheEnvelope(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var reader = new DbContext(custody.Options);
        var prior = await reader
            .Set<ScimIndexKeyEnvelope>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        await using var writer = new DbContext(custody.Options);
        await using var transaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        await ScimIndexKeyEnvelopes.RewrapAsync(
            writer,
            custody.Custody,
            ScimIndexKeyEnvelopeValues.KeyCustody.Binding,
            1,
            cancellationToken);

        // Act
        await transaction.RollbackAsync(cancellationToken);

        // Assert
        var rolledBack = await reader
            .Set<ScimIndexKeyEnvelope>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        Assert.Equal(1, rolledBack.Revision);
        Assert.Equal(prior.Envelope, rolledBack.Envelope);
    }

    [Theory]
    [DatabaseLines]
    public async Task OpenAsync_BindingOfAnotherSource_Throws(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var reader = new DbContext(custody.Options);
        var other = ScimIndexKeyEnvelopeValues.KeyCustody.Binding with { Source = "other" };

        // Act
        var failure = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.OpenAsync(
            reader,
            custody.Custody,
            other,
            cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task RewrapAsync_BindingOfAnotherSource_KeepsTheRevision(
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
        await using var reader = new DbContext(custody.Options);
        var other = ScimIndexKeyEnvelopeValues.KeyCustody.Binding with { Source = "other" };

        // Act
        _ = await Record.ExceptionAsync(() => ScimIndexKeyEnvelopes.RewrapAsync(
            reader,
            custody.Custody,
            other,
            2,
            cancellationToken));

        // Assert
        Assert.Equal(
            2,
            await reader
                .Set<ScimIndexKeyEnvelope>()
                .Select(row => row.Revision)
                .SingleAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task Unprotect_EnvelopeUnderTheBindingOfAnotherSource_ThrowsCryptographicException(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var custody = await KeyCustody.StartAsync(database, cancellationToken);
        await custody.ArrangeCommittedEnvelopeAsync();
        await using var reader = new DbContext(custody.Options);
        var committed = await reader
            .Set<ScimIndexKeyEnvelope>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var other = ScimIndexKeyEnvelopeValues.KeyCustody.Binding with { Source = "other" };

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => custody.Custody.Unprotect(other, committed.Envelope));

        // Assert
        Assert.IsType<CryptographicException>(failure, exactMatch: false);
    }
}
