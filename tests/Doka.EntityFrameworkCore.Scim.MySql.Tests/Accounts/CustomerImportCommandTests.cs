using Doka.Scim.Accounts.Imports;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

/// <summary>
///     The customer import commands of the account sample, run as processes: the directory JSON file as the main
///     source and the personnel CSV file as an extra source of one tenant inventory.
/// </summary>
public sealed class CustomerImportCommandTests
{
    private const string DirectoryFile = """
        [{"personnelNumber":"4711","account":{"login":"sample-user"},"label":"Directory Name"}]
        """;

    private const string PersonnelFile = "4711,de-DE\n";

    private const string TwoUsersFile = """
        [{"personnelNumber":"4711","account":{"login":"sample-user"},"label":"Directory Name"},
        {"personnelNumber":"4712","account":{"login":"other-user"},"label":"Other Name"}]
        """;

    private readonly MySqlServer _server;

    public CustomerImportCommandTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task Main_DirectoryThenPersonnelFile_CreatesTheUserAndPatchesItsLocaleOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateSampleDatabase("customer_import");
        await container.StartAsync(cancellationToken);
        var database = container.GetConnectionString();
        await RunAsync(database, ["import-init"], null, cancellationToken);

        // Act
        var directory = await RunAsync(database, ["import-json", "complete"], DirectoryFile, cancellationToken);
        var personnel = await RunAsync(database, ["import-csv", "changes"], PersonnelFile, cancellationToken);
        var repeated = await RunAsync(database, ["import-csv", "changes"], PersonnelFile, cancellationToken);

        // Assert
        Assert.Equal((0, "User 1: Created"), (directory.ExitCode, directory.Output.Trim()));
        Assert.Equal((0, "User 1: Updated"), (personnel.ExitCode, personnel.Output.Trim()));
        Assert.Equal((0, "User 1: Unchanged"), (repeated.ExitCode, repeated.Output.Trim()));
    }

    [Fact]
    public async Task Main_CompletePersonnelFile_ClearsOnlyTheLocaleItWroteOnTheUnlistedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateSampleDatabase("customer_import_complete");
        await container.StartAsync(cancellationToken);
        var database = container.GetConnectionString();
        await RunAsync(database, ["import-init"], null, cancellationToken);
        await RunAsync(database, ["import-json", "complete"], TwoUsersFile, cancellationToken);
        await RunAsync(database, ["import-csv", "changes"], "4711,de-DE\n4712,fr-FR\n", cancellationToken);

        // Act
        var complete = await RunAsync(database, ["import-csv", "complete"], PersonnelFile, cancellationToken);
        var repeated = await RunAsync(database, ["import-csv", "complete"], PersonnelFile, cancellationToken);

        // Assert
        Assert.Equal(
            (0, "User 1: Unchanged\nUser -: Cleared\nUser locale: 1 of 2 values to clear"),
            (complete.ExitCode, Lines(complete.Output)));

        Assert.Equal((0, "User 1: Unchanged"), (repeated.ExitCode, Lines(repeated.Output)));
    }

    [Fact]
    public async Task Main_PersonnelFileBeforeTheDirectory_ReportsMissingTargetAndFails()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var container = _server.CreateSampleDatabase("customer_import_early");
        await container.StartAsync(cancellationToken);
        var database = container.GetConnectionString();
        await RunAsync(database, ["import-init"], null, cancellationToken);

        // Act
        var personnel = await RunAsync(database, ["import-csv", "changes"], PersonnelFile, cancellationToken);

        // Assert
        Assert.Equal((1, "User 1: MissingTarget"), (personnel.ExitCode, personnel.Output.Trim()));
    }

    [Fact]
    public async Task Main_ImportStoreUnreachable_StopsTheRunWithoutRecordOutcomesOrValues()
    {
        // Act
        var run = await RunAsync(
            "Server=127.0.0.1;Port=1;Database=private-db;Connection Timeout=1;Pooling=False",
            ["import-json", "changes"],
            DirectoryFile.Replace("4711", "employee-4711", StringComparison.Ordinal),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((1, string.Empty), (run.ExitCode, run.Output.Trim()));
        Assert.StartsWith("The import store did not confirm completion.", run.Error.Trim(), StringComparison.Ordinal);
        Assert.DoesNotContain("employee-4711", run.Output + run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("sample-user", run.Output + run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Main_JsonFileWithoutMode_ReportsTheUsageAndFails()
    {
        // Act
        var run = await RunAsync(
            "Server=127.0.0.1;Port=1;Database=fixture",
            ["import-json"],
            DirectoryFile,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(2, run.ExitCode);
        Assert.Equal(
            "Expected import-init, import-json complete|changes <file> or import-csv complete|changes <file>.",
            run.Error.TrimEnd());
    }

    private static string Lines(
        string output
    ) => output
        .Trim()
        .ReplaceLineEndings("\n");

    /// <summary>Runs the sample with the arguments and, when given, a file with the content as last argument.</summary>
    private static async Task<CommandRun> RunAsync(
        string database,
        string[] arguments,
        string? file,
        CancellationToken cancellationToken
    )
    {
        var path = file is null
            ? null
            : Path.GetTempFileName();

        try
        {
            var start = StartCommand();
            start.Environment["SCIM_DEMO_DATABASE"] = database;
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            if (path is not null)
            {
                await File.WriteAllTextAsync(path, file, cancellationToken);
                start.ArgumentList.Add(path);
            }

            using var process = Process.Start(start)
                ?? throw new InvalidOperationException("The sample command did not start.");

            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            return new CommandRun(process.ExitCode, await error, await output);
        }
        finally
        {
            if (path is not null)
            {
                File.Delete(path);
            }
        }
    }

    private static ProcessStartInfo StartCommand()
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        var sample = typeof(CustomerImportCommand).Assembly.GetName()
                .Name
            ?? throw new InvalidOperationException("The sample assembly has no name.");

        var testOutput = new DirectoryInfo(AppContext.BaseDirectory);
        var tests = testOutput.Parent?.Parent
            ?? throw new InvalidOperationException("The test output is not inside the build output tree.");

        start.ArgumentList.Add(Path.Combine(tests.FullName, sample, testOutput.Name, sample + ".dll"));

        return start;
    }

    /// <summary>The exit code and the two output streams of one finished sample command.</summary>
    private sealed record CommandRun(
        int ExitCode,
        string Error,
        string Output
    );
}
