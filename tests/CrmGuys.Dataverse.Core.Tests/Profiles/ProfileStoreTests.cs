using CrmGuys.Dataverse.Core.Authentication;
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
              "version": 3,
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

    [Fact]
    public void Sign_in_settings_round_trip_without_tokens_or_secrets()
    {
        var auth = new ProfileAuth(AuthMode.Interactive, ClientIds.SdkSample, new Guid("22222222-2222-2222-2222-222222222222"))
        {
            Account = new ProfileAccount("someone@contoso.com", "33333333-3333-3333-3333-333333333333.22222222-2222-2222-2222-222222222222"),
        };
        _store.Add(new Profile("dev", Contoso) { Auth = auth });

        var json = File.ReadAllText(_home.ProfilesFile);

        Assert.Equal(auth, _store.Get("dev").Auth);
        Assert.Contains(
            """
                  "auth": {
                    "mode": "interactive",
                    "clientId": "51f81489-12ee-4a9e-aaae-a2591f45987d",
                    "tenantId": "22222222-2222-2222-2222-222222222222",
                    "account": {
                      "username": "someone@contoso.com",
                      "homeAccountId": "33333333-3333-3333-3333-333333333333.22222222-2222-2222-2222-222222222222"
                    },
                    "allowUnencryptedTokenCache": false
                  }
            """,
            json.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_of_format_1_reads_as_profiles_that_have_not_signed_in_and_is_rewritten_as_format_3()
    {
        Directory.CreateDirectory(_home.Path);
        File.WriteAllText(
            _home.ProfilesFile,
            """{ "version": 1, "defaultProfile": "dev", "profiles": [ { "name": "dev", "environment": "https://contoso.crm4.dynamics.com" } ] }""");

        var profile = _store.Get("dev");
        _store.Update(profile with { Solution = new ProfileSolution("core", Guid.Empty) });

        Assert.Null(profile.Auth);
        Assert.Contains("\"version\": 3", File.ReadAllText(_home.ProfilesFile), StringComparison.Ordinal);
        Assert.Equal("dev", _store.DefaultProfileName);
    }

    [Fact]
    public void A_file_of_format_2_reads_as_profiles_without_a_label_language()
    {
        Directory.CreateDirectory(_home.Path);
        File.WriteAllText(
            _home.ProfilesFile,
            """{ "version": 2, "profiles": [ { "name": "dev", "environment": "https://contoso.crm4.dynamics.com", "auth": { "mode": "clientSecret", "clientId": "44444444-4444-4444-4444-444444444444", "tenantId": "22222222-2222-2222-2222-222222222222" } } ] }""");

        var profile = _store.Get("dev");

        Assert.Null(profile.Language);
        Assert.Equal(AuthMode.ClientSecret, profile.Auth!.Mode);
    }

    [Fact]
    public void A_profile_without_the_read_only_setting_allows_changes()
    {
        Directory.CreateDirectory(_home.Path);
        File.WriteAllText(
            _home.ProfilesFile,
            """{ "version": 3, "profiles": [ { "name": "dev", "environment": "https://contoso.crm4.dynamics.com", "language": 1031 } ] }""");

        Assert.False(_store.Get("dev").ReadOnly);
    }

    [Fact]
    public void The_read_only_setting_is_written_only_while_it_is_on_and_keeps_older_versions_out()
    {
        _store.Add(new Profile("dev", Contoso));
        _store.Add(new Profile("prod", Contoso) { ReadOnly = true });

        Assert.True(_store.Get("prod").ReadOnly);
        Assert.False(_store.Get("dev").ReadOnly);
        var json = File.ReadAllText(_home.ProfilesFile);
        Assert.Contains("\"version\": 4", json, StringComparison.Ordinal);
        Assert.Contains("\"readOnly\": true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"readOnly\": false", json, StringComparison.Ordinal);

        _store.Update(_store.Get("prod") with { ReadOnly = false });

        json = File.ReadAllText(_home.ProfilesFile);
        Assert.Contains("\"version\": 3", json, StringComparison.Ordinal);
        Assert.DoesNotContain("readOnly", json, StringComparison.Ordinal);
    }

    [Fact]
    public void The_label_language_round_trips()
    {
        _store.Add(new Profile("dev", Contoso) { Language = 1031 });

        Assert.Equal(1031, _store.Get("dev").Language);
        Assert.Contains("\"language\": 1031", File.ReadAllText(_home.ProfilesFile), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(70000)]
    public void A_profile_refuses_a_number_that_is_no_language_code(int lcid) =>
        Assert.Throws<InputException>(() => new Profile("dev", Contoso) { Language = lcid });

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "profiles": [ { "name": "dev", "environment": "http://insecure.example.com" } ] }""")]
    [InlineData("""{ "profiles": [ { "name": "bad name", "environment": "https://contoso.crm4.dynamics.com" } ] }""")]
    [InlineData("""{ "profiles": [ { "name": "a", "environment": "x.com" }, { "name": "A", "environment": "y.com" } ] }""")]
    [InlineData("null")]
    [InlineData("""{ "profiles": [ { "name": "dev", "environment": "x.com", "language": 12 } ] }""")]
    [InlineData("""{ "profiles": [ { "name": "dev", "environment": "x.com", "auth": { "mode": "password", "clientId": "51f81489-12ee-4a9e-aaae-a2591f45987d", "tenantId": "22222222-2222-2222-2222-222222222222" } } ] }""")]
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
        File.WriteAllText(_home.ProfilesFile, """{ "version": 5, "profiles": [] }""");

        var ex = Assert.Throws<ProfileException>(() => _store.List());

        Assert.Contains("newer version", ex.Message, StringComparison.Ordinal);
    }
}
