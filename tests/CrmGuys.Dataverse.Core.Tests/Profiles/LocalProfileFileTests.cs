using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Profiles;

public sealed class LocalProfileFileTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Write_then_Find_from_a_subdirectory_returns_the_file()
    {
        var written = LocalProfileFile.Write(_temp.Path, "dev");
        var nested = _temp.CreateDirectory("a", "b");

        Assert.Equal(written, LocalProfileFile.Find(nested));
        Assert.Equal("dev\n", File.ReadAllText(written.Path));
    }

    [Fact]
    public void Find_trims_whitespace_around_the_name()
    {
        File.WriteAllText(_temp.Combine(LocalProfileFile.FileName), "  dev \r\n");

        Assert.Equal("dev", LocalProfileFile.Find(_temp.Path)?.ProfileName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("dev\nprod")]
    public void A_file_without_a_valid_name_fails(string content)
    {
        File.WriteAllText(_temp.Combine(LocalProfileFile.FileName), content);

        Assert.Throws<ProfileException>(() => LocalProfileFile.Find(_temp.Path));
    }

    [Fact]
    public void Write_rejects_an_invalid_name()
    {
        Assert.Throws<InputException>(() => LocalProfileFile.Write(_temp.Path, "../escape"));
    }
}
