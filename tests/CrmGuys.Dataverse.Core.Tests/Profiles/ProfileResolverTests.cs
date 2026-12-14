using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Profiles;

public sealed class ProfileResolverTests : IDisposable
{
    private static readonly EnvironmentUrl Contoso = EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com");

    private readonly TempDirectory _temp = new();
    private readonly ProfileStore _store;
    private readonly ProfileResolver _resolver;
    private readonly string _project;
    private readonly string _nested;

    public ProfileResolverTests()
    {
        _store = new ProfileStore(new DvHome(_temp.Combine("home")));
        _resolver = new ProfileResolver(_store);
        foreach (var name in new[] { "option", "variable", "local", "default" })
        {
            _store.Add(new Profile(name, Contoso));
        }

        _store.SetDefault("default");
        _project = _temp.CreateDirectory("project");
        _nested = _temp.CreateDirectory("project", "src", "deep");
        LocalProfileFile.Write(_project, "local");
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void The_option_wins_over_everything()
    {
        var resolved = _resolver.Resolve(new ProfileSelection("option", "variable", _nested));

        Assert.Equal(("option", ProfileSource.Option), (resolved?.Profile.Name, resolved?.Source));
    }

    [Fact]
    public void The_environment_variable_wins_over_the_local_file_and_default()
    {
        var resolved = _resolver.Resolve(new ProfileSelection(null, "variable", _nested));

        Assert.Equal(("variable", ProfileSource.EnvironmentVariable), (resolved?.Profile.Name, resolved?.Source));
    }

    [Fact]
    public void The_nearest_local_file_above_the_working_directory_wins_over_the_default()
    {
        var resolved = _resolver.Resolve(new ProfileSelection(null, null, _nested));

        Assert.Equal(("local", ProfileSource.LocalFile), (resolved?.Profile.Name, resolved?.Source));
        Assert.Equal(Path.Combine(_project, LocalProfileFile.FileName), resolved?.LocalFilePath);
    }

    [Fact]
    public void A_nearer_local_file_overrides_one_further_up()
    {
        LocalProfileFile.Write(_nested, "option");

        var resolved = _resolver.Resolve(new ProfileSelection(null, null, _nested));

        Assert.Equal("option", resolved?.Profile.Name);
    }

    [Fact]
    public void The_default_profile_applies_when_nothing_else_selects_one()
    {
        var resolved = _resolver.Resolve(new ProfileSelection(" ", "", _temp.CreateDirectory("elsewhere")));

        Assert.Equal(("default", ProfileSource.Default), (resolved?.Profile.Name, resolved?.Source));
    }

    [Fact]
    public void Nothing_is_resolved_without_any_selection()
    {
        _store.Remove("default");

        Assert.Null(_resolver.Resolve(new ProfileSelection(null, null, _temp.CreateDirectory("elsewhere"))));
    }

    [Theory]
    [InlineData("missing", null, "the --profile option")]
    [InlineData(null, "missing", "the DV_PROFILE environment variable")]
    public void A_selected_profile_that_does_not_exist_fails_and_names_its_source(string? option, string? variable, string source)
    {
        var ex = Assert.Throws<ProfileException>(() => _resolver.Resolve(new ProfileSelection(option, variable, _nested)));

        Assert.Contains("'missing'", ex.Message, StringComparison.Ordinal);
        Assert.Contains(source, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_local_file_naming_a_missing_profile_fails_instead_of_falling_back()
    {
        LocalProfileFile.Write(_nested, "missing");

        var ex = Assert.Throws<ProfileException>(() => _resolver.Resolve(new ProfileSelection(null, null, _nested)));

        Assert.Contains(Path.Combine(_nested, LocalProfileFile.FileName), ex.Message, StringComparison.Ordinal);
    }
}
