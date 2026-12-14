using System.Text.Json;
using CrmGuys.Dataverse.Core.Solutions;

namespace CrmGuys.Dataverse.Core.Tests.Solutions;

public class SolutionVersionTests
{
    [Theory]
    [InlineData("1.0", "1.0.0.0")]
    [InlineData("1.2.3", "1.2.3.0")]
    [InlineData("1.2.3.4", "1.2.3.4")]
    [InlineData("01.002.0.2147483647", "1.2.0.2147483647")]
    public void Parse_accepts_two_to_four_numbers(string input, string expected)
    {
        Assert.Equal(expected, SolutionVersion.Parse(input).ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1..2")]
    [InlineData("1.-2")]
    [InlineData("1.+2")]
    [InlineData("1. 2")]
    [InlineData("1.2a")]
    [InlineData("1.2147483648")]
    [InlineData("١.٢")]
    public void Parse_rejects_anything_else(string? input)
    {
        Assert.False(SolutionVersion.TryParse(input, out _));
        Assert.Throws<InputException>(() => SolutionVersion.Parse(input));
    }

    [Fact]
    public void Increment_resets_the_parts_after_the_incremented_one()
    {
        var version = new SolutionVersion(1, 2, 3, 4);

        Assert.Equal(new SolutionVersion(2, 0, 0, 0), version.Increment(SolutionVersionPart.Major));
        Assert.Equal(new SolutionVersion(1, 3, 0, 0), version.Increment(SolutionVersionPart.Minor));
        Assert.Equal(new SolutionVersion(1, 2, 4, 0), version.Increment(SolutionVersionPart.Build));
        Assert.Equal(new SolutionVersion(1, 2, 3, 5), version.Increment(SolutionVersionPart.Revision));
    }

    [Fact]
    public void Increment_refuses_to_overflow()
    {
        Assert.Throws<InputException>(() => new SolutionVersion(1, 0, int.MaxValue, 0).Increment(SolutionVersionPart.Build));
    }

    [Fact]
    public void Serialises_to_json_as_a_string()
    {
        var json = JsonSerializer.Serialize(new SolutionVersion(1, 2, 0, 3));

        Assert.Equal("\"1.2.0.3\"", json);
        Assert.Equal(new SolutionVersion(1, 2, 0, 3), JsonSerializer.Deserialize<SolutionVersion>(json));
    }
}
