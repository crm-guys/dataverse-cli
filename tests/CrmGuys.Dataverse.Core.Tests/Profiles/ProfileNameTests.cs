using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Core.Tests.Profiles;

public class ProfileNameTests
{
    [Theory]
    [InlineData("dev")]
    [InlineData("Dev-2_eu")]
    [InlineData("1st")]
    public void Valid_names_are_accepted(string name)
    {
        Assert.True(ProfileName.IsValid(name));
        ProfileName.Validate(name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-dev")]
    [InlineData("_dev")]
    [InlineData("my profile")]
    [InlineData("dev/test")]
    [InlineData("..")]
    [InlineData("äöü")]
    public void Invalid_names_are_rejected(string? name)
    {
        Assert.False(ProfileName.IsValid(name));
        Assert.Throws<InputException>(() => ProfileName.Validate(name));
    }

    [Fact]
    public void Names_longer_than_64_characters_are_rejected()
    {
        Assert.True(ProfileName.IsValid(new string('a', 64)));
        Assert.False(ProfileName.IsValid(new string('a', 65)));
    }

    [Fact]
    public void A_profile_cannot_be_created_with_an_invalid_name()
    {
        Assert.Throws<InputException>(() => new Profile("no good", EnvironmentUrl.Parse("contoso.crm.dynamics.com")));
    }
}
