using FlowFocus.Core.Enums;
using FlowFocus.Presentation.Editor;
using FluentAssertions;

namespace FlowFocus.Tests.Presentation;

public class EstimatedTimeConverterTests
{
    [Theory]
    [InlineData(null, null, TimeFormat.Minutes)]
    [InlineData(0, 0, TimeFormat.Minutes)]
    [InlineData(45, 45, TimeFormat.Minutes)]
    [InlineData(60, 1, TimeFormat.Hours)]
    [InlineData(90, 90, TimeFormat.Minutes)]
    [InlineData(120, 2, TimeFormat.Hours)]
    public void FromMinutes_ConvertsAsExpected(int? minutes, int? expectedValue, TimeFormat expectedFormat)
    {
        var (value, format) = EstimatedTimeConverter.FromMinutes(minutes);

        value.Should().Be(expectedValue);
        format.Should().Be(expectedFormat);
    }

    [Theory]
    [InlineData(null, TimeFormat.Minutes, null)]
    [InlineData(null, TimeFormat.Hours, null)]
    [InlineData(35, TimeFormat.Minutes, 35)]
    [InlineData(3, TimeFormat.Hours, 180)]
    public void ToMinutes_ConvertsAsExpected(int? value, TimeFormat format, int? expectedMinutes)
    {
        var minutes = EstimatedTimeConverter.ToMinutes(value, format);

        minutes.Should().Be(expectedMinutes);
    }
}
