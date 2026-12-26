using System.Linq;
using System.Text;
using System.Text.Json;

namespace Doka.Scim.Tests.Credentials;

public sealed class ScimPasswordPreparationTests
{
    [Fact]
    public void Vectors_IndependentSet_HasSeventyOneEntries()
    {
        // Act
        var count = ScimPasswordVectors
            .All()
            .Count();

        // Assert
        Assert.Equal(71, count);
    }

    [Theory]
    [MemberData(nameof(VectorsWithPreparedForm))]
    public void PrepareForComparison_VectorWithPreparedForm_ReturnsPreparedUtf8(
        bool hybrid,
        string id
    )
    {
        // Arrange
        var preparation = new ScimPasswordPreparation(hybrid);
        var vector = Vector(id);

        // Act
        using var comparison = preparation.PrepareForComparison(vector.Input);

        // Assert
        Assert.Equal(
            Encoding.UTF8.GetBytes(Assert.IsType<string>(vector.Prepared, exactMatch: false)),
            comparison
                .GetUtf8Bytes()
                .ToArray());
    }

    [Theory]
    [MemberData(nameof(VectorsWithoutPreparedForm))]
    public void PrepareForComparison_VectorWithoutPreparedForm_ThrowsArgumentException(
        bool hybrid,
        string id
    )
    {
        // Arrange
        var preparation = new ScimPasswordPreparation(hybrid);
        var vector = Vector(id);

        // Act
        var error = Record.Exception(() => preparation.PrepareForComparison(vector.Input));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [MemberData(nameof(VectorsWithoutPreparedForm))]
    public void TryPrepareForComparison_VectorWithoutPreparedForm_ReturnsFalse(
        bool hybrid,
        string id
    )
    {
        // Arrange
        var preparation = new ScimPasswordPreparation(hybrid);
        var vector = Vector(id);

        // Act
        var valid = preparation.TryPrepareForComparison(vector.Input, out var prepared);

        // Assert
        Assert.False(valid);
        Assert.Null(prepared);
    }

    [Theory]
    [MemberData(nameof(VectorsWithAcceptedLength))]
    public void PrepareForAssignment_VectorWithAcceptedLength_ReturnsPreparedUtf8(
        bool hybrid,
        string id
    )
    {
        // Arrange
        var preparation = new ScimPasswordPreparation(hybrid);
        var vector = Vector(id);

        // Act
        using var assignment = preparation.PrepareForAssignment(vector.Input);

        // Assert
        Assert.Equal(
            Encoding.UTF8.GetBytes(Assert.IsType<string>(vector.Prepared, exactMatch: false)),
            assignment
                .GetUtf8Bytes()
                .ToArray());
    }

    [Theory]
    [MemberData(nameof(VectorsWithRejectedLength))]
    public void TryPrepareForAssignment_VectorWithRejectedLength_ReturnsFalse(
        bool hybrid,
        string id
    )
    {
        // Arrange
        var preparation = new ScimPasswordPreparation(hybrid);
        var vector = Vector(id);

        // Act
        var valid = preparation.TryPrepareForAssignment(vector.Input, 15, 1024, out var prepared);

        // Assert
        Assert.False(valid);
        Assert.Null(prepared);
    }

    [Theory]
    [MemberData(nameof(VectorsWithRejectedLength))]
    public void PrepareForAssignment_VectorWithRejectedLength_ThrowsArgumentException(
        bool hybrid,
        string id
    )
    {
        // Arrange
        var preparation = new ScimPasswordPreparation(hybrid);
        var vector = Vector(id);

        // Act
        var error = Record.Exception(() => preparation.PrepareForAssignment(vector.Input));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Serialize_PreparedCredential_WritesNoMembers()
    {
        // Arrange
        using var prepared = new ScimPasswordPreparation().PrepareForComparison($"A{(char)0x030A}");

        // Act
        var json = JsonSerializer.Serialize(prepared);

        // Assert
        Assert.Equal("{}", json);
    }

    [Fact]
    public void Dispose_OwnedCredential_ClearsBorrowedBytes()
    {
        // Arrange
        var prepared = new ScimPasswordPreparation().PrepareForComparison($"A{(char)0x030A}");
        var borrowed = prepared.GetUtf8Bytes();

        // Act
        prepared.Dispose();

        // Assert
        Assert.Equal(2, borrowed.Length);
        Assert.False(borrowed.ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void GetUtf8Bytes_DisposedCredential_ThrowsObjectDisposedException()
    {
        // Arrange
        var prepared = new ScimPasswordPreparation().PrepareForComparison($"A{(char)0x030A}");
        prepared.Dispose();

        // Act
        var error = Record.Exception(() => prepared
            .GetUtf8Bytes()
            .ToArray());

        // Assert
        Assert.IsType<ObjectDisposedException>(error);
    }

    [Fact]
    public void PrepareForAssignment_DecomposedInputAtComposedMaximum_ReturnsComposedBytes()
    {
        // Arrange
        var longest = string.Concat(Enumerable.Repeat($"α{(char)0x0313}{(char)0x0300}{(char)0x0345}", 1024));

        // Act
        using var prepared = new ScimPasswordPreparation().PrepareForAssignment(longest);

        // Assert
        Assert.Equal(
            Encoding.UTF8.GetBytes(new string('ᾂ', 1024)),
            prepared
                .GetUtf8Bytes()
                .ToArray());
    }

    [Fact]
    public void PrepareForAssignment_ProvablyTooLongInput_ThrowsEarlyWithoutEchoingInput()
    {
        // Arrange
        var preparation = new ScimPasswordPreparation();
        var huge = new string((char)0x0300, 2_000_000);

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Record.Exception(() => preparation.PrepareForAssignment(huge));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        var rejection = Assert.IsType<ArgumentException>(error);
        Assert.DoesNotContain(
            huge
                .AsSpan(0, 3)
                .ToString(),
            rejection.Message,
            StringComparison.Ordinal);

        Assert.True(allocated < 100_000);
    }

    [Fact]
    public void PrepareForComparison_InputBeyondAssignmentBounds_ReturnsPreparedBytes()
    {
        // Arrange
        var input = InputBeyondAssignmentBounds();
        var profile = new ScimPasswordPreparation(useQualifiedHostNormalization: true);

        // Act
        using var prepared = profile.PrepareForComparison(input);

        // Assert
        Assert.Equal(
            Encoding.UTF8.GetBytes(input),
            prepared
                .GetUtf8Bytes()
                .ToArray());
    }

    [Fact]
    public void PrepareForAssignment_InputBeyondAssignmentBounds_ThrowsArgumentException()
    {
        // Arrange
        var input = InputBeyondAssignmentBounds();
        var profile = new ScimPasswordPreparation(useQualifiedHostNormalization: true);

        // Act
        var error = Record.Exception(() => profile.PrepareForAssignment(input));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void TryNormalize_SequenceOutsideHostClass_ReturnsNull()
    {
        // Act
        var normalized = ScimPasswordHostNormalization.TryNormalize($"q{(char)0x0315}{(char)0x0300}");

        // Assert
        Assert.Null(normalized);
    }

    [Fact]
    public void TryNormalize_InputLongerThanHostBound_ReturnsNull()
    {
        // Act
        var normalized = ScimPasswordHostNormalization.TryNormalize(new string('e', 129));

        // Assert
        Assert.Null(normalized);
    }

    [Fact]
    public void TryNormalize_ComposableSequenceInHostClass_ReturnsNfcBytesOrDeclines()
    {
        // Act
        var normalized = ScimPasswordHostNormalization.TryNormalize($"e{(char)0x0301}E{(char)0x0301}!");

        // Assert
        // WHY: Invariant globalization can decline the host route; the public path still enforces pinned NFC.
        Assert.True(normalized is null || normalized.SequenceEqual([0xe9, 0xc9, 0x21]));
    }

    [Fact]
    public void PrepareForComparison_HostNormalizationEnabled_ReturnsPinnedNfcBytes()
    {
        // Act
        using var result = new ScimPasswordPreparation(true).PrepareForComparison($"e{(char)0x0301}E{(char)0x0301}!");

        // Assert
        Assert.Equal(
            "éÉ!"u8.ToArray(),
            result
                .GetUtf8Bytes()
                .ToArray());
    }

    public static TheoryData<bool, string> VectorsWithPreparedForm() => Rows(vector => vector.Prepared is not null);

    public static TheoryData<bool, string> VectorsWithoutPreparedForm() => Rows(vector => vector.Prepared is null);

    public static TheoryData<bool, string> VectorsWithAcceptedLength() => Rows(vector => vector.LengthAccepted);

    public static TheoryData<bool, string> VectorsWithRejectedLength() => Rows(vector => !vector.LengthAccepted);

    private static TheoryData<bool, string> Rows(
        Func<(string Id, string Input, string? Prepared, bool LengthAccepted), bool> selected
    )
    {
        var rows = new TheoryData<bool, string>();
        foreach (var hybrid in new[] { false, true })
        {
            foreach (var vector in ScimPasswordVectors
                .All()
                .Where(selected))
            {
                rows.Add(hybrid, vector.Id);
            }
        }

        return rows;
    }

    private static (string Id, string Input, string? Prepared, bool LengthAccepted) Vector(
        string id
    ) => ScimPasswordVectors
        .All()
        .Single(vector => vector.Id == id);

    private static string InputBeyondAssignmentBounds() => new string('・', 25000) + "あ";
}
