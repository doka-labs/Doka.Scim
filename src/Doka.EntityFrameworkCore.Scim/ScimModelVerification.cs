namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimModelVerification : IInterceptor
{
    private static readonly ConditionalWeakTable<IModel, VerifiedBinding> s_verified = new();
    private readonly IServiceProvider _services;

    public ScimModelVerification(
        IServiceProvider services
    )
    {
        _services = services;
    }

    internal void Validate(
        IModel initialized
    )
    {
        var options = _services.GetRequiredService<IDbContextOptions>();
        var binding = options.FindExtension<ScimStoreOptions>()
            ?.Binding;

        if (binding is null)
        {
            return;
        }

        var sqlServerTarget = ScimSqlServerTarget.Read(options);
        var providerName = _services.GetRequiredService<IDatabaseProvider>()
            .Name;

        if (!Equals(
            initialized.FindAnnotation(ScimSqlServerTarget.Annotation)
                ?.Value,
            sqlServerTarget))
        {
            throw new InvalidOperationException(
                "The SCIM model was built for a different or unverified SQL Server EF "
                + "target. Regenerate the host model.");
        }

        if (!s_verified.TryGetValue(initialized, out var verified))
        {
            var conventions = _services.GetRequiredService<IProviderConventionSetBuilder>();
            verified = s_verified.GetValue(initialized, model => Verify(model, binding, providerName, conventions));
        }

        if (verified.Binding != binding
            || verified.ProviderName != providerName)
        {
            throw new InvalidOperationException("The SCIM model belongs to another prefix or database provider.");
        }
    }

    private static VerifiedBinding Verify(
        IModel actual,
        ScimModelBinding binding,
        string providerName,
        IProviderConventionSetBuilder providerConventions
    )
    {
        binding.Validate(actual);
        var conventions = providerConventions.CreateConventionSet();
        conventions.ModelInitializedConventions.RemoveAll(convention => convention is DbSetFindingConvention);
        conventions.EntityTypeAddedConventions.Add(new ScimStorageMetadataConvention());
        var template = new ModelBuilder(conventions);
        ScimModelCustomizer.Configure(((IConventionModel)template.Model).Builder, binding);
        var requiredModel = template.FinalizeModel();
        foreach (var required in requiredModel
            .GetEntityTypes()
            .Where(entity => entity.ClrType.Assembly == typeof(ScimModelBinding).Assembly))
        {
            var mapped = actual.FindEntityType(required.ClrType);
            if (mapped is null
                || mapped.GetScimTableName() != required.GetTableName())
            {
                throw new InvalidOperationException(
                    $"The SCIM model is missing the configured table for {required.ClrType.Name}.");
            }

            CheckProperties(required, mapped);
            CheckConstraints(required, mapped);
        }

        if (providerName == "Doka.EntityFrameworkCore.MySql")
        {
            ScimIdOrderPrefix.Validate(actual);
        }

        ScimAccessPathIndexes.Validate(actual, providerName);

        return new VerifiedBinding(binding, providerName);
    }

    private static void CheckProperties(
        IReadOnlyTypeBase expected,
        IReadOnlyTypeBase mapped
    )
    {
        foreach (var field in expected.GetProperties())
        {
            var actual = mapped.FindProperty(field.Name);
            if (actual is null
                || actual.ClrType != field.ClrType
                || actual.IsNullable != field.IsNullable
                || actual.GetMaxLength() != field.GetMaxLength()
                || actual.IsUnicode() != field.IsUnicode()
                || actual.IsFixedLength() != field.IsFixedLength()
                || actual.GetPrecision() != field.GetPrecision()
                || actual.GetScale() != field.GetScale()
                || actual.ValueGenerated != field.ValueGenerated
                || (field.IsConcurrencyToken && !actual.IsConcurrencyToken))
            {
                throw new InvalidOperationException(
                    $"The SCIM model is missing the required property {expected.Name}.{field.Name}.");
            }
        }

        foreach (var field in expected.GetComplexProperties())
        {
            var target = mapped.FindComplexProperty(field.Name);
            if (target is null
                || target.ComplexType.ClrType != field.ComplexType.ClrType
                || target.IsNullable != field.IsNullable)
            {
                throw new InvalidOperationException(
                    $"The SCIM model is missing the required complex property {expected.Name}.{field.Name}.");
            }

            CheckProperties(field.ComplexType, target.ComplexType);
        }
    }

    private static void CheckConstraints(
        IReadOnlyEntityType required,
        IReadOnlyEntityType mapped
    )
    {
        var keys = required
            .GetKeys()
            .All(key => mapped
                .GetKeys()
                .Any(candidate => candidate.IsPrimaryKey() == key.IsPrimaryKey()
                    && SameFields(key.Properties, candidate.Properties)));

        var indexes = required
            .GetIndexes()
            .All(index => mapped
                .GetIndexes()
                .Any(candidate
                    => candidate.IsUnique == index.IsUnique && SameFields(index.Properties, candidate.Properties)));

        var links = required
            .GetForeignKeys()
            .All(fk => mapped
                .GetForeignKeys()
                .Any(candidate => candidate.PrincipalEntityType.ClrType == fk.PrincipalEntityType.ClrType
                    && candidate.DeleteBehavior == fk.DeleteBehavior
                    && SameFields(fk.Properties, candidate.Properties)
                    && SameFields(fk.PrincipalKey.Properties, candidate.PrincipalKey.Properties)));

        if (!keys
            || !indexes
            || !links)
        {
            throw new InvalidOperationException(
                $"The SCIM model has an incomplete key, index or relationship for {required.ClrType.Name}.");
        }
    }

    private static bool SameFields(
        IReadOnlyList<IReadOnlyProperty> left,
        IReadOnlyList<IReadOnlyProperty> right
    ) => left.Count == right.Count
        && left
            .Select(p => p.Name)
            .SequenceEqual(right.Select(p => p.Name), StringComparer.Ordinal);

    private sealed record VerifiedBinding(
        ScimModelBinding Binding,
        string ProviderName
    );
}
