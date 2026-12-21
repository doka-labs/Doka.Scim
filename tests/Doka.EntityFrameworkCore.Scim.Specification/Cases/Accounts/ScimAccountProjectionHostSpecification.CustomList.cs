namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionHostSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task PostAsync_ContactsWithLabelsAndAProtectedSibling_Returns201(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var contacts = await ContactLabels.StartAsync(Server, databaseLevel, efLevel);

        // Act
        using var posted = await contacts.PostAsync();

        // Assert
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
    }

    [Theory]
    [DatabaseLines]
    public async Task PostAsync_ContactsWithLabelsAndAProtectedSibling_ProjectsOnlyTheAssignedLabelsInOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var contacts = await ContactLabels.StartAsync(Server, databaseLevel, efLevel);

        // Act
        using var posted = await contacts.PostAsync();

        // Assert
        var local = await contacts.ReadLocalAsync();
        Assert.Equal(("Bravo / Alpha", true), (local.Name, local.LocalGrant));
        Assert.NotEmpty(contacts.Received);
        Assert.All(contacts.Received, values => Assert.Equal(["Bravo", "Alpha"], values));
    }

    [Theory]
    [DatabaseLines(1, "Updated / Alpha", "Updated,Alpha")]
    [DatabaseLines(2, "Updated", "Updated")]
    public async Task PatchAsync_LabelReplacedOrRemoved_ProjectsTheRemainingLabels(
        int databaseLevel,
        int efLevel,
        int step,
        string name,
        string labels
    )
    {
        // Arrange
        await using var contacts = await ContactLabels.StartAsync(Server, databaseLevel, efLevel);
        await contacts.ArrangeAsync(step - 1);

        // Act
        using var response = await contacts.PatchStepAsync(step);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var local = await contacts.ReadLocalAsync();
        Assert.Equal((name, true), (local.Name, local.LocalGrant));
        Assert.NotEmpty(contacts.Received);
        Assert.All(contacts.Received, values => Assert.Equal(labels.Split(','), values));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_LastLabelRemoved_ClearsTheNameWithoutConvertingAnyLabel(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var contacts = await ContactLabels.StartAsync(Server, databaseLevel, efLevel);
        await contacts.ArrangeAsync(2);

        // Act
        using var response = await contacts.PatchStepAsync(3);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var local = await contacts.ReadLocalAsync();
        Assert.Equal((null, true), (local.Name, local.LocalGrant));
        Assert.Empty(contacts.Received);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_EveryLabelRemoved_ReturnsEachContactWithoutLabelOrProtectedToken(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var contacts = await ContactLabels.StartAsync(Server, databaseLevel, efLevel);
        await contacts.ArrangeAsync(3);

        // Act
        using var fetched = await contacts.Client.GetAsync(
            new Uri(contacts.Path, UriKind.Relative),
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var remaining = JsonDocument.Parse(await fetched.Content.ReadAsByteArrayAsync(TestCancellationToken));
        var entries = remaining
            .RootElement
            .GetProperty(ScimAccountProjectionHostValues.ContactLabels.Schema)
            .GetProperty("contacts");

        Assert.Equal(3, entries.GetArrayLength());
        Assert.DoesNotContain(ContactLabels.Secret, remaining.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.All(entries.EnumerateArray(), entry => Assert.False(entry.TryGetProperty("label", out _)));
        Assert.True(
            await contacts
                .Db
                .Set<ScimPrivateAttributeRecord>()
                .AnyAsync(TestCancellationToken));
    }
}
