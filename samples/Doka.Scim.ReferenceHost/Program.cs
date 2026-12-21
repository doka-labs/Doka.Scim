using Doka.Scim.ReferenceHost;

if (args is ["diagnose-store", ..])
{
    if (args.Length != 1)
    {
        Console.Error.WriteLine("Expected diagnose-store without arguments.");
        return 2;
    }

    var configuration = WebApplication.CreateBuilder()
        .Configuration;

    var result = await ReferenceStoreReadiness.InspectAsync(configuration, CancellationToken.None);
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                reachable = result.Reachable,
                migrations = result.MigrationState,
                missing = result.Missing,
                unexpected = result.Unexpected,
            }));

    return result.Ready
        ? 0
        : 1;
}

var activate = args is ["activate-entra", _];
var diagnose = args is ["diagnose-password-search"];
var diagnoseEntra = args is ["diagnose-entra", _];
if (args is ["activate-entra" or "diagnose-entra" or "diagnose-password-search", ..]
    && !(activate || diagnose || diagnoseEntra))
{
    Console.Error.WriteLine(
        "Expected activate-entra <subject>, diagnose-entra <subject>, or diagnose-password-search.");

    return 2;
}

var builder = WebApplication.CreateBuilder(
    activate || diagnose || diagnoseEntra
        ? []
        : args);

if (diagnose || diagnoseEntra)
{
    builder.Logging.ClearProviders();
}

await using var app = ReferenceHostApplication.Build(builder);
if (activate)
{
    await ReferenceProfileCommand.ActivateAsync(app.Services, args[1], app.Lifetime.ApplicationStopping);
}
else if (diagnoseEntra)
{
    var status = await ReferenceProfileCommand.InspectAsync(app.Services, args[1], app.Lifetime.ApplicationStopping);
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                feature = status.Feature,
                state = status.State.ToString(),
                reason = status.Reason,
                remedy = status.Remedy,
            }));
}
else if (diagnose)
{
    var missing = ScimSearchHosting.InspectPasswordEquality(app.Services);
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                feature = "password.eq",
                state = missing.Count == 0
                    ? "Available"
                    : "MissingPrerequisite",
                missing = missing.Select(item => item.Feature),
                diagnostics = missing.Select(item => new
                {
                    prerequisite = item.Feature,
                    reason = item.Reason,
                    remedy = item.Remedy,
                }),
            }));
}
else
{
    await app.RunAsync();
}

return 0;
