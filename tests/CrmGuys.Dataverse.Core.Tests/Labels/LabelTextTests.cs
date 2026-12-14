using CrmGuys.Dataverse.Core.Labels;

namespace CrmGuys.Dataverse.Core.Tests.Labels;

public sealed class LabelTextTests
{
    [Fact]
    public void A_single_part_is_the_default_language_text()
    {
        var label = LabelText.Parse("Project");

        Assert.Equal("Project", label.Text);
        Assert.Empty(label.Translations);
    }

    [Fact]
    public void Later_parts_are_translations_by_language_code()
    {
        var label = LabelText.Parse("Project|1031=Projekt|1036=Projet");

        Assert.Equal("Project", label.Text);
        Assert.Equal(new Dictionary<int, string> { [1031] = "Projekt", [1036] = "Projet" }, label.Translations);
    }

    [Fact]
    public void The_first_part_is_text_even_when_it_looks_like_a_translation()
    {
        Assert.Equal("2024=Year", LabelText.Parse("2024=Year").Text);
    }

    [Fact]
    public void A_backslash_escapes_the_separator_and_itself()
    {
        var label = LabelText.Parse(@"A\|B \\ C|1031=D\|E");

        Assert.Equal(@"A|B \ C", label.Text);
        Assert.Equal("D|E", label.Translations[1031]);
        Assert.Equal(@"A\|B \\ C|1031=D\|E", label.ToString());
    }

    [Fact]
    public void Other_backslashes_stay_as_they_are()
    {
        Assert.Equal(@"C:\temp", LabelText.Parse(@"C:\temp").Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("|1031=Projekt")]
    [InlineData("Project|Projekt")]
    [InlineData("Project|=Projekt")]
    [InlineData("Project|german=Projekt")]
    [InlineData("Project|12=Projekt")]
    [InlineData("Project|1031=")]
    [InlineData("Project|1031=Projekt|1031=Vorhaben")]
    public void Invalid_labels_are_input_errors(string value) =>
        Assert.Throws<InputException>(() => LabelText.Parse(value));
}
