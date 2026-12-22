namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimResourceServiceSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ReloadedContacts_KeepTheirSpellingsLabelsAndPrimaryAssignment(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        const string address = "Sales@example.org";
        const string phone = "tel:+493012345;ext=7";
        var type = ScimIdentityResourceTypes.User;
        var body = ContactsBody(address, phone);

        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            type,
            ScimResourceInputValidator.Parse(body, type),
            TestCancellationToken);

        await using var reader = lab.NewContext();

        // Act
        var loaded = await CreateStore(reader)
            .GetAsync(ScimResourceServiceValues.Shared.Scope, type, Id(created), TestCancellationToken);

        // Assert
        Assert.NotNull(loaded);
        var emails = loaded
            .Resource
            .GetProperty("emails")
            .EnumerateArray()
            .ToDictionary(item => item
                    .GetProperty("type")
                    .GetString()
                ?? "");

        Assert.Equal(2, emails.Count);
        Assert.Equal(
            address,
            emails["on-call"]
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            address,
            emails["work"]
                .GetProperty("value")
                .GetString());

        Assert.True(
            emails["work"]
                .GetProperty("primary")
                .GetBoolean());

        Assert.False(
            emails["on-call"]
                .TryGetProperty("primary", out var preferred)
            && preferred.GetBoolean());

        Assert.All(emails.Values, item => Assert.False(item.TryGetProperty("display", out _)));
        var number = Assert.Single(
            loaded
                .Resource
                .GetProperty("phoneNumbers")
                .EnumerateArray());

        Assert.Equal(
            phone,
            number
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "switchboard",
            number
                .GetProperty("type")
                .GetString());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task ReplaceAsync_HostTrackingDefault_IncrementsTheRevision(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var lab = await CreateTrackingLabAsync(databaseLevel, efLevel, tracking);
        var type = ScimIdentityResourceTypes.User;
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            type,
            Anna(true, "First"),
            TestCancellationToken);

        // Act
        var updated = await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            type,
            Id(created),
            Anna(false, "Second"),
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, updated.Revision);
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task GetAsync_ReplacedUnderTheHostTrackingDefault_ReturnsTheReplacedValues(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var lab = await CreateTrackingLabAsync(databaseLevel, efLevel, tracking);
        var id = await CreateReplacedAnnaAsync(lab);
        await using var next = lab.NewContext();

        // Act
        var saved = await CreateStore(next)
            .GetAsync(
                ScimResourceServiceValues.Shared.Scope,
                ScimIdentityResourceTypes.User,
                id,
                TestCancellationToken);

        // Assert
        Assert.NotNull(saved);
        Assert.False(
            saved
                .Resource
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(
            "Second",
            saved
                .Resource
                .GetProperty("name")
                .GetProperty("familyName")
                .GetString());
    }

    [Theory]
    [DatabaseLines(QueryTrackingBehavior.NoTracking)]
    [DatabaseLines(QueryTrackingBehavior.NoTrackingWithIdentityResolution)]
    public async Task DeleteAsync_UserReadUnderTheHostTrackingDefault_RemovesItAndJournalsEveryStep(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        await using var lab = await CreateTrackingLabAsync(databaseLevel, efLevel, tracking);
        var type = ScimIdentityResourceTypes.User;
        var id = await CreateReplacedAnnaAsync(lab);
        await using var next = lab.NewContext();
        var store = CreateStore(next);
        _ = await store.GetAsync(ScimResourceServiceValues.Shared.Scope, type, id, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.");

        // Act
        await store.DeleteAsync(ScimResourceServiceValues.Shared.Scope, type, id, null, TestCancellationToken);

        // Assert
        await using var check = lab.NewContext();
        Assert.Null(
            await CreateStore(check)
                .GetAsync(ScimResourceServiceValues.Shared.Scope, type, id, TestCancellationToken));

        Assert.Equal(
            ["create", "replace", "delete"],
            await check
                .Set<ScimJournalEntry>()
                .OrderBy(item => item.Revision)
                .Select(item => item.Operation)
                .ToArrayAsync(TestCancellationToken));
    }

    /// <summary>A user with one address under two labels, one of them primary, and one labeled phone number.</summary>
    private static byte[] ContactsBody(
        string address,
        string phone
    ) => JsonSerializer.SerializeToUtf8Bytes(
        new
        {
            schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
            userName = "contacts",
            emails = new object[]
            {
                new
                {
                    value = address,
                    type = "work",
                    primary = true,
                },
                new
                {
                    type = "on-call",
                    value = address,
                },
            },
            phoneNumbers = new[]
            {
                new
                {
                    value = phone,
                    type = "switchboard",
                },
            },
        });

    private static ScimResourceInput Anna(
        bool active,
        string family
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                userName = "anna",
                active,
                name = new { familyName = family },
            }),
        ScimIdentityResourceTypes.User);

    private static async Task<string> CreateReplacedAnnaAsync(
        ServiceLab lab
    )
    {
        var type = ScimIdentityResourceTypes.User;
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            type,
            Anna(true, "First"),
            TestCancellationToken);

        var id = Id(created);
        var updated = await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            type,
            id,
            Anna(false, "Second"),
            null,
            TestCancellationToken);

        RequireOutcome(created.Revision + 1, updated.Revision);

        return id;
    }

    private Task<ServiceLab> CreateTrackingLabAsync(
        int databaseLevel,
        int efLevel,
        QueryTrackingBehavior tracking
    ) => CreateLabAsync(
        databaseLevel,
        efLevel,
        builder => builder
            .UseScimStore()
            .UseQueryTrackingBehavior(tracking));
}
