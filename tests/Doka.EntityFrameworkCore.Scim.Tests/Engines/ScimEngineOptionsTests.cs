using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.EntityFrameworkCore.Scim.Tests.Engines;

public sealed class ScimEngineOptionsTests
{
    [Fact]
    public void Info_SameServices_SharesTheServiceProviderAcrossServerLevels()
    {
        // Arrange
        var first = new ScimEngineOptions
        {
            Interceptor = typeof(FirstInterceptor),
            SqlServerLevel = 150,
        }.Info;

        var second = new ScimEngineOptions
        {
            Interceptor = typeof(FirstInterceptor),
            SqlServerLevel = 160,
        }.Info;

        // Act
        var shared = first.ShouldUseSameServiceProvider(second);

        // Assert
        Assert.True(shared);
        Assert.Equal(first.GetServiceProviderHashCode(), second.GetServiceProviderHashCode());
    }

    [Fact]
    public void Info_AnotherInterceptor_NeedsItsOwnServiceProvider()
    {
        // Arrange
        var first = new ScimEngineOptions { Interceptor = typeof(FirstInterceptor) }.Info;
        var second = new ScimEngineOptions { Interceptor = typeof(SecondInterceptor) }.Info;

        // Act
        var shared = first.ShouldUseSameServiceProvider(second);

        // Assert
        Assert.False(shared);
        Assert.NotEqual(first.GetServiceProviderHashCode(), second.GetServiceProviderHashCode());
    }

    [Fact]
    public void ApplyServices_AppliedTwice_RegistersTheInterceptorOnce()
    {
        // Arrange
        var engine = new ScimEngineOptions { Interceptor = typeof(FirstInterceptor) };
        var services = new ServiceCollection();

        // Act
        engine.ApplyServices(services);
        engine.ApplyServices(services);

        // Assert
        var registration = Assert.Single(services, entry => entry.ServiceType == typeof(IInterceptor));
        Assert.Equal(typeof(FirstInterceptor), registration.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
    }

    private sealed class FirstInterceptor : IInterceptor;

    private sealed class SecondInterceptor : IInterceptor;
}
