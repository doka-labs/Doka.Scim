namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimModelInitializer : IModelRuntimeInitializer
{
    private readonly IModelRuntimeInitializer _inner;

    public ScimModelInitializer(
        IModelRuntimeInitializer inner
    )
    {
        _inner = inner;
    }

    public IModel Initialize(
        IModel model,
        bool designTime = true,
        IDiagnosticsLogger<DbLoggerCategory.Model.Validation>? validationLogger = null
    )
    {
        var initialized = _inner.Initialize(model, designTime, validationLogger);

        // WHY: EF initializes a separate keyless model for each unmapped SqlQuery result type.
        if (validationLogger is not null
            && (designTime
                || model.FindAnnotation("AdHocModel")
                    ?.Value is not true))
        {
            var verification = validationLogger.Interceptors?.Aggregate<ScimModelVerification>()
                ?? throw new InvalidOperationException(
                    "The SCIM model requires the scoped EF model validation interceptor.");

            verification.Validate(initialized);
        }

        return initialized;
    }
}
