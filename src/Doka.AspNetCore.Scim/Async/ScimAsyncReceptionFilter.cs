namespace Doka.AspNetCore.Scim.Async;

/// <summary>Records the reception of each HTTP request, from which an accepted request measures its wait.</summary>
internal sealed class ScimAsyncReceptionFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(
        Action<IApplicationBuilder> next
    ) => app =>
    {
        // WHY: Only an accepted asynchronous request measures its wait from reception, so a host without
        // asynchronous execution gets no middleware.
        if (ScimFeatureActivation.For(app.ApplicationServices)
            .AsyncAccepts)
        {
            app.Use(static (context, proceed) =>
            {
                context.Features.Set(Capture(context));

                return proceed(context);
            });
        }

        next(app);
    };

    internal static ScimAsyncReception Capture(
        HttpContext context
    )
    {
        if (context.Features.Get<ScimAsyncReception>() is { } existing)
        {
            return existing;
        }

        var clock = context.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;

        return new ScimAsyncReception(clock, clock.GetTimestamp());
    }
}
