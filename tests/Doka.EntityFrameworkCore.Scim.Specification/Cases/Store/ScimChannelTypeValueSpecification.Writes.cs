using Doka.Scim.Protocol.Conditions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelTypeValueSpecification<TServer>
{
    private const string NewWorkAndOther = """
        [{"type":"work","value":"b@work.example"},{"type":"other","value":"b@other.example"}]
        """;

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutOfTheVisibleElements_KeepsTheElementsOfOtherTypes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Put,
            id,
            Put("b@work.example"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=b@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchReplacingTheWholeAttribute_KeepsTheElementsOfOtherTypes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Patch,
            id,
            Operation("replace", "emails", """[{"type":"work","value":"b@work.example"}]"""),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=b@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchRemovingTheWholeAttribute_KeepsTheElementsOfOtherTypes(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Patch,
            id,
            Removal("emails"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchFilterMatchingOnlyAHiddenElement_LeavesTheElementUnchanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Patch,
            id,
            Removal("emails[value eq \"a@other.example\"]"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchReplacingThroughAFilterOnAHiddenElement_RejectsWith400AndKeepsIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Patch,
            id,
            Operation("replace", "emails[value eq \"a@other.example\"].value", "\"b@other.example\""),
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.BadRequest,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchFilterMatchingAVisibleElement_ChangesThatElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Patch,
            id,
            Removal("emails[value eq \"a@work.example\"]"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchAddingAnElementOfAHiddenType_IgnoresThatElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Patch,
            id,
            Operation("add", "emails", NewWorkAndOther),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example", "work=b@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchAddingAnElementOfAHiddenTypeOnARejectingChannel_RejectsWith400(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields()
            .RejectingUnknownMembers("w");

        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => RunAsync(
            host,
            fields,
            "w",
            ScimHttpMethods.Patch,
            id,
            Operation("add", "emails", NewWorkAndOther),
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.BadRequest,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutChangingAReadOnlyTypeValue_RejectsWith403AndKeepsTheElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => RunAsync(
            host,
            fields,
            "r",
            ScimHttpMethods.Put,
            id,
            Put("b@work.example", """,{"type":"home","value":"b@home.example"}"""),
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutOmittingAReadOnlyTypeValue_KeepsItsElements(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "r",
            ScimHttpMethods.Put,
            id,
            Put("b@work.example"),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=b@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchRemovingAReadOnlyTypeValue_RejectsWith403AndKeepsTheElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => RunAsync(
            host,
            fields,
            "r",
            ScimHttpMethods.Patch,
            id,
            Removal("emails"),
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PutWithAnEqualReadOnlyTypeValue_AcceptsAndKeepsTheStoredSpelling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var outcome = await RunAsync(
            host,
            fields,
            "r",
            ScimHttpMethods.Put,
            id,
            Put("b@work.example", """,{"type":"home","value":"A@HOME.example"}"""),
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=b@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    private static Task<ScimResourceOperationOutcome> RunAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string channel,
        string method,
        string id,
        string body,
        CancellationToken cancellationToken
    ) => ScimChannelHarness.ExecuteAsync(
        host,
        ScimChannelHarness.Scope(fields, channel),
        method,
        id,
        body,
        ScimConditionFields.None,
        cancellationToken);

    private static string Put(
        string work,
        string more = ""
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
        "emails":[{"type":"work","value":"{{work}}"}{{more}}]}
        """;
}
