namespace Doka.EntityFrameworkCore.Scim.Tests.Attributes;

public sealed class ScimOrderedValueTests
{
    [Theory]
    [InlineData("-0.00E+9", "01")]
    [InlineData("1", "020100000001300200")]
    [InlineData("0.0012500", "0200FFFFFFFECC02030600")]
    [InlineData("-125", "00FEFFFFFFFECDFDFCF9FF")]
    [InlineData("10E+1000000000000000000", "020100000013313030303030303030303030303030303030310200")]
    [InlineData("-0.1e-10000000000000000000", "00FF000000143130303030303030303030303030303030303031FDFF")]
    public void ForNumber_StoredWireValue_ProducesTheByteCompatibleStoredKey(
        string wireValue,
        string storedKey
    )
    {
        // Act
        var key = ScimOrderedValues.ForNumber(wireValue);

        // Assert
        Assert.Equal(storedKey, Convert.ToHexString(key));
    }

    [Fact]
    public void ForNumber_RandomDecimalsAcrossPrecisionScalesAndSigns_PreservesNumericOrder()
    {
        // Arrange
        var random = new Random(7643);
        List<decimal> numbers = [];
        for (var i = 0; i < 2048; i++)
        {
            numbers.Add(
                new decimal(random.Next(), random.Next(), random.Next(), random.Next(2) == 0, (byte)random.Next(29)));
        }

        // Act
        var values = numbers
            .Select(number => (Number: number,
                Key: ScimOrderedValues.ForNumber(number.ToString(CultureInfo.InvariantCulture))))
            .OrderBy(value => value.Number)
            .ToList();

        // Assert
        for (var i = 1; i < values.Count; i++)
        {
            Assert.Equal(
                Math.Sign(
                    values[i - 1]
                        .Number
                        .CompareTo(values[i].Number)),
                Math.Sign(
                    values[i - 1]
                        .Key
                        .AsSpan()
                        .SequenceCompareTo(values[i].Key)));
        }
    }

    [Theory]
    [InlineData("1000.000e999999999999999999999", "1.0e1000000000000000000002")]
    [InlineData("0.00100e1000000000000000000000", "1.0e999999999999999999997")]
    [InlineData("100.0e-1000000000000000000000", "1.0e-999999999999999999998")]
    [InlineData("-0.000e999999999999999999999", "0")]
    public void ForNumber_EquivalentLargeExponents_ShareOneComparisonKey(
        string left,
        string right
    )
    {
        // Act
        var leftKey = ScimOrderedValues.ForNumber(left);
        var rightKey = ScimOrderedValues.ForNumber(right);

        // Assert
        Assert.Equal(leftKey, rightKey);
    }

    [Fact]
    public void ForDateTime_RandomInstantsInChangingZones_PreservesInstantOrder()
    {
        // Arrange
        var random = new Random(7644);
        List<DateTimeOffset> instants = [];
        for (var i = 0; i < 2048; i++)
        {
            var utc = new DateTimeOffset(
                2000,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero).AddTicks(random.NextInt64(-1000000000000L, 1000000000000L));

            instants.Add(utc.ToOffset(TimeSpan.FromMinutes(random.Next(-56, 57) * 15)));
        }

        // Act
        var values = instants
            .Select(local => (Instant: local.UtcTicks,
                Encoded: ScimOrderedValues.ForDateTime(local.ToString("O", CultureInfo.InvariantCulture))))
            .OrderBy(value => value.Instant)
            .ToList();

        // Assert
        Assert.All(values, value => Assert.True(value.Encoded.HasTimeZone));
        for (var i = 1; i < values.Count; i++)
        {
            Assert.Equal(
                Math.Sign(
                    values[i - 1]
                        .Instant
                        .CompareTo(values[i].Instant)),
                Math.Sign(
                    values[i - 1]
                        .Encoded
                        .Order
                        .AsSpan()
                        .SequenceCompareTo(values[i].Encoded.Order)));
        }
    }
}
