namespace Doka.Scim;

internal sealed class ScimDppCurve
{
    private static readonly ScimDppCurve s_p256 = new(
        ECCurve.NamedCurves.nistP256,
        "FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF",
        "5AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B");

    private static readonly ScimDppCurve s_p384 = new(
        ECCurve.NamedCurves.nistP384,
        "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEFFFFFFFF0000000000000000FFFFFFFF",
        "B3312FA7E23EE7E4988E056BE3F82D19181D9C6EFE8141120314088F5013875AC656398D8A2ED19D2A85C8EDD3EC2AEF");

    private static readonly ScimDppCurve s_p521 = new(
        ECCurve.NamedCurves.nistP521,
        "01FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
        + "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF",
        "0051953EB9618E1C9A1F929A21A0B68540EEA2DA725B99B315F3B8B489918EF109"
        + "E156193951EC7E937B1652C0BD3BB1BF073573DF883D2C34F1EF451FD46B503F00");

    private readonly BigInteger _coefficient;
    private readonly ECCurve _namedCurve;

    private readonly BigInteger _prime;

    private ScimDppCurve(
        ECCurve namedCurve,
        string primeHex,
        string coefficientHex
    )
    {
        _namedCurve = namedCurve;
        _coefficient = new BigInteger(Convert.FromHexString(coefficientHex), true, true);
        _prime = new BigInteger(Convert.FromHexString(primeHex), true, true);
    }

    internal static ScimDppCurve? FromIdentifier(
        string oid
    ) => oid switch
    {
        "1.2.840.10045.3.1.7" => s_p256,
        "1.3.132.0.34" => s_p384,
        "1.3.132.0.35" => s_p521,
        _ => null,
    };

    internal bool CanImport(
        ReadOnlySpan<byte> compressed
    )
    {
        if (compressed.Length != 1 + _prime.GetByteCount(isUnsigned: true)
            || compressed[0] is not (2 or 3))
        {
            return false;
        }

        var coordinate = compressed[1..];
        var x = new BigInteger(coordinate, isUnsigned: true, isBigEndian: true);
        if (x >= _prime)
        {
            return false;
        }

        // WHY: SEC 1 section 2.3.4. All three named fields have p = 3 mod 4 and a = -3.
        var rhs = ((x * x - 3) * x + _coefficient) % _prime;
        var y = BigInteger.ModPow(rhs, (_prime + 1) / 4, _prime);
        if (y * y % _prime != rhs)
        {
            return false;
        }

        if (y.IsEven != (compressed[0] == 2))
        {
            y = _prime - y;
        }

        if (y >= _prime)
        {
            return false;
        }

        var yBytes = new byte[coordinate.Length];
        var destination = yBytes.AsSpan(coordinate.Length - y.GetByteCount(isUnsigned: true));
        if (!y.TryWriteBytes(destination, out _, isUnsigned: true, isBigEndian: true))
        {
            return false;
        }

        try
        {
            using var publicKey = ECDiffieHellman.Create(
                new ECParameters
                {
                    Curve = _namedCurve,
                    Q = new ECPoint
                    {
                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        X = coordinate.ToArray(),
                        Y = yBytes,
                    },
                });

            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
