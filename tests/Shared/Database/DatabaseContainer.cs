// WHY: Linked sources compile in projects with different global usings, so they import what they use; in a
// project with matching global usings these directives look redundant, which the cleanup must not act on.
// ReSharper disable RedundantUsingDirective

#pragma warning disable IDE0005

using System;
using System.Data.Common;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Doka.Scim.TestInfrastructure;

/// <summary>Starts the one database server of a test assembly from a pinned image.</summary>
internal static class DatabaseContainer
{
    /// <summary>Returns a password that satisfies the complexity rules of every engine.</summary>
    public static string NewPassword() => "Db1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    /// <summary>
    /// Restricts the published ports of a module container to the loopback interface, so that the database of a
    /// test run is never reachable from another machine.
    /// </summary>
    public static TBuilder BindToLoopback<TBuilder, TContainer, TConfiguration>(
        ContainerBuilder<TBuilder, TContainer, TConfiguration> builder
    )
        where TBuilder : ContainerBuilder<TBuilder, TContainer, TConfiguration>
        where TContainer : IContainer
        where TConfiguration : IContainerConfiguration => builder.WithCreateParameterModifier(parameters =>
    {
        var ports = parameters.HostConfig?.PortBindings
            ?? throw new InvalidOperationException("Missing database port binding.");

        foreach (var binding in ports.Values.SelectMany(bindings => bindings))
        {
            binding.HostIP = "127.0.0.1";
        }
    });

    /// <summary>
    /// Waits until the server accepts a connection. An image may restart its server while it initializes, so a
    /// published port alone does not prove readiness.
    /// </summary>
    public static async Task WaitUntilReadyAsync(
        Func<DbConnection> connect,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            await using var connection = connect();
            try
            {
                await connection.OpenAsync(cancellationToken);
                return;
            }
            catch (DbException) when (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            }
        }
    }
}
