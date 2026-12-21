using System.Data;

namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimSqliteHash : DbCommandInterceptor
{
    private static readonly ConditionalWeakTable<DbConnection, Lazy<bool>> s_connections = new();
    private static readonly ConditionalWeakTable<Type, MethodInfo> s_factories = new();

    public override DbCommand CommandInitialized(
        CommandEndEventData eventData,
        DbCommand result
    )
    {
        if (result.Connection is { } connection
            && eventData.Context?.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            _ = s_connections.GetValue(connection, static sqlite => new Lazy<bool>(() => Register(sqlite)))
                .Value;
        }

        return result;
    }

    private static bool Register(
        DbConnection sqlite
    )
    {
        var factory = s_factories.GetValue(sqlite.GetType(), ResolveFactory);
        var register = factory.CreateDelegate<Action<string, Func<string?, string?>, bool>>(sqlite);

        void Install() => register(
            ScimRelationalHash.SqliteFunction,
            static value => value is null
                ? null
                : ScimRelationalHash.Sha256Ascii(value),
            true);

        // WHY: Microsoft.Data.Sqlite 10.0.16 restores functions without their deterministic flag on reopen.
        sqlite.StateChange += (_, state) =>
        {
            if (state.CurrentState == ConnectionState.Open)
            {
                Install();
            }
        };

        if (sqlite.State == ConnectionState.Open)
        {
            Install();
        }

        return true;
    }

    private static MethodInfo ResolveFactory(
        Type connectionType
    ) => connectionType
        .GetMethods()
        .Single(method => method is
            {
                DeclaringType.FullName: "Microsoft.Data.Sqlite.SqliteConnection",
                Name: "CreateFunction",
                IsGenericMethodDefinition: true,
            }
            && method.GetGenericArguments()
                .Length
            == 2
            && method.GetParameters() is [var name, var callback, var deterministic]
            && name.ParameterType == typeof(string)
            && callback.ParameterType.IsGenericType
            && callback.ParameterType.GetGenericTypeDefinition() == typeof(Func<,>)
            && deterministic.ParameterType == typeof(bool))
        .MakeGenericMethod(typeof(string), typeof(string));
}
