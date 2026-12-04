using DwgStreets.Core.Geometry;
using Xunit;

namespace DwgStreets.Core.Tests.Geometry;

public class StationFormatTests
{
    [Theory]
    [InlineData(0, "ПК 0+00.00")]
    [InlineData(350, "ПК 3+50.00")]
    [InlineData(1234.5, "ПК 12+34.50")]
    [InlineData(305.2, "ПК 3+05.20")]
    [InlineData(399.999, "ПК 4+00.00")]
    [InlineData(-12.5, "ПК -0+12.50")]
    [InlineData(-0.001, "ПК 0+00.00")]
    public void Format(double station, string expected) =>
        Assert.Equal(expected, StationFormat.Format(station));

    [Fact]
    public void FormatWithoutDecimals() =>
        Assert.Equal("ПК 3+51", StationFormat.Format(350.6, 0));

    [Theory]
    [InlineData("ПК 3+50", 350)]
    [InlineData("пк3+50,5", 350.5)]
    [InlineData("3+50.25", 350.25)]
    [InlineData("350", 350)]
    [InlineData(" 12.75 ", 12.75)]
    [InlineData("-0+12.5", -12.5)]
    [InlineData("PK 10+00", 1000)]
    public void Parse(string text, double expected)
    {
        Assert.True(StationFormat.TryParse(text, out var station));
        Near.Equal(expected, station);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ПК")]
    [InlineData("3+150")]
    [InlineData("3.5+10")]
    [InlineData("abc")]
    [InlineData("1e3")]
    public void ParseRejects(string? text) =>
        Assert.False(StationFormat.TryParse(text, out _));
}
