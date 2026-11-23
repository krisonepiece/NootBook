using NootBook.Domain.Common;

namespace NootBook.Tests.Domain;

public sealed class TimeRangeTests
{
    [Fact]
    public void Pad_NearMediaBounds_ClampsToZeroAndLimit()
    {
        var padded = TimeRange.FromMilliseconds(50, 950).Pad(100, 1000);

        Assert.Equal(0, padded.StartMs);
        Assert.Equal(1000, padded.EndMs);
    }

    [Fact]
    public void Shift_BeforeZero_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeRange.FromMilliseconds(100, 200).Shift(-101));

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(10, 10)]
    public void Constructor_InvalidBounds_Throws(long start, long end) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeRange.FromMilliseconds(start, end));
}
