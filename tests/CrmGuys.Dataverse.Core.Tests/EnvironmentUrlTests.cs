using CrmGuys.Dataverse.Core;

namespace CrmGuys.Dataverse.Core.Tests;

public class EnvironmentUrlTests
{
    [Theory]
    [InlineData("https://contoso.crm4.dynamics.com")]
    [InlineData("https://contoso.crm4.dynamics.com/")]
    [InlineData("  https://Contoso.CRM4.dynamics.com  ")]
    [InlineData("contoso.crm4.dynamics.com")]
    [InlineData("https://contoso.crm4.dynamics.com/main.aspx?appid=00000000-0000-0000-0000-000000000000#x")]
    [InlineData("https://contoso.crm4.dynamics.com/api/data/v9.2/")]
    public void Parse_normalises_to_the_environment_root(string input)
    {
        var url = EnvironmentUrl.Parse(input);

        Assert.Equal("https://contoso.crm4.dynamics.com", url.ToString());
        Assert.Equal(new Uri("https://contoso.crm4.dynamics.com/"), url.Root);
    }

    [Fact]
    public void Urls_for_the_same_environment_are_equal()
    {
        Assert.Equal(
            EnvironmentUrl.Parse("contoso.crm4.dynamics.com"),
            EnvironmentUrl.Parse("https://CONTOSO.crm4.dynamics.com/main.aspx"));
    }

    [Fact]
    public void DefaultScope_and_WebApiBase_derive_from_the_root()
    {
        var url = EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com/");

        Assert.Equal("https://contoso.crm4.dynamics.com/.default", url.DefaultScope);
        Assert.Equal(new Uri("https://contoso.crm4.dynamics.com/api/data/v9.2/"), url.WebApiBase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://contoso.crm4.dynamics.com")]
    [InlineData("ftp://contoso.crm4.dynamics.com")]
    [InlineData("https://user:secret@contoso.crm4.dynamics.com")]
    [InlineData("https://")]
    [InlineData("not a url")]
    public void Parse_rejects_invalid_input(string input)
    {
        Assert.Throws<FormatException>(() => EnvironmentUrl.Parse(input));
        Assert.False(EnvironmentUrl.TryParse(input, out var url));
        Assert.Null(url);
    }

    [Fact]
    public void TryParse_rejects_null()
    {
        Assert.False(EnvironmentUrl.TryParse(null, out _));
    }
}
