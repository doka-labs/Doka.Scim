using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace Doka.EntityFrameworkCore.Scim;

internal sealed class ScimRelationalHashTranslation : IMethodCallTranslatorPlugin, IMethodCallTranslator
{
    private readonly IDbContextOptions _options;
    private readonly IEnumerable<IDatabaseProvider> _providers;
    private readonly ISqlExpressionFactory _sql;

    public ScimRelationalHashTranslation(
        ISqlExpressionFactory sql,
        IEnumerable<IDatabaseProvider> providers,
        IDbContextOptions options
    )
    {
        _sql = sql;
        _providers = providers;
        _options = options;
    }

    public SqlExpression? Translate(
        SqlExpression? instance,
        MethodInfo method,
        IReadOnlyList<SqlExpression> arguments,
        IDiagnosticsLogger<DbLoggerCategory.Query> logger
    )
    {
        if (method.DeclaringType != typeof(ScimRelationalHash)
            || method.Name != nameof(ScimRelationalHash.Sha256Ascii))
        {
            return null;
        }

        var input = _sql.ApplyDefaultTypeMapping(arguments[0]);

        return _providers.Single(p => p.IsConfigured(_options))
                .Name switch
            {
                "Microsoft.EntityFrameworkCore.Sqlite" => _sql.Function(
                    ScimRelationalHash.SqliteFunction,
                    [input],
                    true,
                    [true],
                    typeof(string)),
                "Doka.EntityFrameworkCore.MySql" => MySql(input),
                "Npgsql.EntityFrameworkCore.PostgreSQL" => Postgres(input),
                "Microsoft.EntityFrameworkCore.SqlServer" => SqlServer(input),
                _ => throw new NotSupportedException(
                    "The selected relational provider has no qualified SCIM digest translation."),
            };
    }

    public IEnumerable<IMethodCallTranslator> Translators => [this];

    private SqlExpression MySql(
        SqlExpression input
    )
    {
        var ascii = _sql.Function(
            "CONVERT",
            [input, _sql.Fragment("CHAR CHARACTER SET ascii")],
            true,
            [true, false],
            typeof(string));

        var digest = _sql.Function("SHA2", [ascii, _sql.Constant(256)], true, [true, false], typeof(string));

        return _sql.Function("LOWER", [digest], true, [true], typeof(string));
    }

    private SqlExpression Postgres(
        SqlExpression input
    )
    {
        var bytes = _sql.Function("convert_to", [input, _sql.Constant("UTF8")], true, [true, false], typeof(byte[]));
        var digest = _sql.Function("sha256", [bytes], true, [true], typeof(byte[]));

        return _sql.Function("encode", [digest, _sql.Constant("hex")], true, [true, false], typeof(string));
    }

    private SqlExpression SqlServer(
        SqlExpression input
    )
    {
        var ascii = _sql.Function(
            "CONVERT",
            [_sql.Fragment("varchar(max)"), input],
            true,
            [false, true],
            typeof(string));

        var digest = _sql.Function(
            "HASHBYTES",
            [_sql.Constant("SHA2_256"), ascii],
            true,
            [false, true],
            typeof(byte[]));

        var hex = _sql.Function(
            "CONVERT",
            [_sql.Fragment("varchar(64)"), digest, _sql.Constant(2)],
            true,
            [false, true, false],
            typeof(string));

        return _sql.Function("LOWER", [hex], true, [true], typeof(string));
    }
}
