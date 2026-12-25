using Doka.Scim.Accounts.Integrations;

// WHY: The source is not disposed, because Ctrl+C can arrive until the process ends and the handler still uses it.
var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

if (args is
    [
        "import-init" or "import-json" or "import-csv",
        ..,
    ])
{
    try
    {
        return await CustomerImportCommand.RunAsync(args, stop.Token);
    }
    catch (Exception error) when (error is DbException
        or DbUpdateException
        or ScimProtocolException { Status: >= ScimHttpStatusCodes.InternalServerError })
    {
        Console.Error.WriteLine(
            args[0] switch
            {
                "import-init" => "The import database could not be initialized.",
                _ => "The import store did not confirm completion. After resolving the store error, run the same "
                    + "file again.",
            });

        return 1;
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        Console.Error.WriteLine("Import cancelled.");
        return 130;
    }
}

if (args.Length != 1
    || args[0] is not ("shared" or "outbox" or "outbox-retry" or "custom" or "check-config"))
{
    Console.Error.WriteLine(
        "Usage: dotnet run --project samples/Doka.Scim.Accounts -- shared|outbox|outbox-retry|custom|check-config|"
        + "import-init|import-json|import-csv");

    return 2;
}

static string Required(
    string key
) => Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
    ? value
    : throw new InvalidOperationException(
        "Set " + key + " to a connection string for an empty demonstration database.");

if (args[0] == "check-config")
{
    DirectoryExamples.CheckConfiguration();
    Console.WriteLine("Verified mapping configuration.");

    return 0;
}

var engine = DemoAdapter.Engine;
var database = Required("SCIM_DEMO_DATABASE");
switch (args[0])
{
    case "shared": await DirectoryExamples.SharedAsync(engine, database, stop.Token); break;
    case "outbox":
        await DirectoryExamples.OutboxAsync(engine, database, Required("SCIM_DEMO_RECIPIENT"), false, stop.Token);
        break;
    case "outbox-retry":
        await DirectoryExamples.OutboxAsync(engine, database, Required("SCIM_DEMO_RECIPIENT"), true, stop.Token);
        break;
    case "custom": await DirectoryExamples.CustomAsync(engine, database, stop.Token); break;
}

Console.WriteLine("Verified " + args[0] + " example.");
return 0;
