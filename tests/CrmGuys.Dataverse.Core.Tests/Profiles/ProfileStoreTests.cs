using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Profiles;

public sealed class ProfileStoreTests : IDisposable
{
    private static readonly EnvironmentUrl Contoso = EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com");

    private readonly TempDirectory _temp = new();
    private readonly DvHome _home;
    private readonly ProfileStore _store;

    public ProfileStoreTests()
    {
        _home = new DvHome(_temp.Combine("home"));
        _store = new ProfileStore(_home);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void A_missing_file_means_no_profiles_and_no_default()
    {
        Assert.Empty(_store.List());
        Assert.Null(_store.DefaultProfileName);
        Assert.False(File.Exists(_home.ProfilesFile));
    }

    [Fact]
    public void Added_profiles_round_trip_with_publisher_and_solution()
    {
        var profile = new Profile("dev", Contoso)
        {
            Publisher = new ProfilePublisher("contoso", Guid.NewGuid(), "cts"),
            Solution = new ProfileSolution("contoso_core", Guid.NewGuid()),
        };

        _store.Add(profile);

        Assert.Equal(profile, new ProfileStore(_home).Find("dev"));
    }

    [Fact]
    public void Profiles_are_listed_by_name_and_found_regardless_of_case()
    {
        _store.Add(new Profile("test", Contoso));
        _store.Add(new Profile("Dev", Contoso));

        Assert.Equal(["Dev", "test"], _store.List().Select(p => p.Name));
        Assert.Equal("Dev", _store.Find("DEV")?.Name);
        Assert.Null(_store.Find("prod"));
    }

    [Fact]
    public void Adding_a_name_that_exists_in_another_case_fails()
    {
        _store.Add(new Profile("dev", Contoso));

        var ex = Assert.Throws<ProfileException>(() => _store.Add(new Profile("DEV", Contoso)));
        Assert.Contains("already exists", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Update_replaces_the_profile_and_fails_for_an_unknown_name()
    {
        _store.Add(new Profile("dev", Contoso));
        var changed = _store.Get("dev") with { Solution = new ProfileSolution("core", Guid.NewGuid()) };

        _store.Update(changed);

        Assert.Equal(changed, _store.Get("dev"));
        Assert.Throws<ProfileException>(() => _store.Update(new Profile("prod", Contoso)));
    }

    [Fact]
    public void Removing_the_default_profile_clears_the_default()
    {
        _store.Add(new Profile("dev", Contoso));
        _store.Add(new Profile("test", Contoso));
        _store.SetDefault("DEV");
        Assert.Equal("dev", _store.DefaultProfileName);

        _store.Remove("dev");

        Assert.Null(_store.DefaultProfileName);
        Assert.Equal(["test"], _store.List().Select(p => p.Name));
    }

    [Fact]
    public void Remove_and_SetDefault_fail_for_an_unknown_name()
    {
        Assert.Throws<ProfileException>(() => _store.Remove("dev"));
        Assert.Throws<ProfileException>(() => _store.SetDefault("dev"));
        Assert.Throws<ProfileException>(() => _store.Get("dev"));
    }

    [Fact]
    public void The_file_holds_no_more_than_names_urls_and_ids()
    {
        _store.Add(new Profile("dev", Contoso) { Solution = new ProfileSolution("core", Guid.Empty) });
        _store.SetDefault("dev");

        var json = File.ReadAllText(_home.ProfilesFile);

        Assert.Equal(
            """
            {
              "version": 1,
              "defaultProfile": "dev",
              "profiles": [
                {
                  "name": "dev",
                  "environment": "https://contoso.crm4.dynamics.com",
                  "solution": {
                    "uniqueName": "core",
                    "id": "00000000-0000-0000-0000-000000000000"
                  }
                }
              ]
            }
            """,
            json.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "profiles": [ { "name": "dev", "environment": "http://insecure.example.com" } ] }""")]
    [InlineData("""{ "profiles": [ { "name": "bad name", "environment": "https://contoso.crm4.dynamics.com" } ] }""")]
    [InlineData("""{ "profiles": [ { "name": "a", "environment": "x.com" }, { "name": "A", "environment": "y.com" } ] }""")]
    [InlineData("null")]
    public void An_invalid_file_fails_and_is_left_alone(string content)
    {
        Directory.CreateDirectory(_home.Path);
        File.WriteAllText(_home.ProfilesFile, content);

        var ex = Assert.Throws<ProfileException>(() => _store.Add(new Profile("dev", Contoso)));

        Assert.Contains(_home.ProfilesFile, ex.Message, StringComparison.Ordinal);
        Assert.Equal(content, File.ReadAllText(_home.ProfilesFile));
    }

    [Fact]
    public void A_file_from_a_newer_format_fails()
    {
        Directory.CreateDirectory(_home.Path);
        File.WriteAllText(_home.ProfilesFile, """{ "version": 2, "profiles": [] }""");

        var ex = Assert.Throws<ProfileException>(() => _store.List());

        Assert.Contains("newer version", ex.Message, StringComparison.Ordinal);
    }
}
