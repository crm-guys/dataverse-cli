using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Authentication;

public sealed class ConnectionTargetResolverTests : IDisposable
{
    private const string Tenant = "22222222-2222-2222-2222-222222222222";
    private const string OwnApp = "44444444-4444-4444-4444-444444444444";

    private readonly TempDirectory _temp = new();
    private readonly ProfileStore _store;
    private readonly Dictionary<string, string> _variables = [];
    private readonly string _work;

    public ConnectionTargetResolverTests()
    {
        _store = new ProfileStore(new DvHome(_temp.Combine("home")));
        _work = _temp.CreateDirectory("work");
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Without_environment_variables_the_profile_is_the_target()
    {
        _store.Add(new Profile("dev", EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com")));
        _store.SetDefault("dev");

        var target = Resolve();

        Assert.NotNull(target);
        Assert.Equal("dev", target.ProfileName);
        Assert.Equal("dev", target.AffinityScope);
        Assert.Null(target.Auth);
    }

    [Fact]
    public void Without_environment_variables_or_profiles_there_is_no_target()
    {
        Assert.Null(Resolve());
    }

    [Fact]
    public void Environment_variables_configure_a_client_secret_run_without_a_profile()
    {
        SetAll();

        var target = Resolve();

        Assert.NotNull(target);
        Assert.Null(target.Profile);
        Assert.Equal("https://fabrikam.crm.dynamics.com", target.Environment.ToString());
        Assert.Equal(new ProfileAuth(AuthMode.ClientSecret, new Guid(OwnApp), new Guid(Tenant)), target.Auth);
        Assert.Equal(AffinityStore.EnvironmentScope, target.AffinityScope);
    }

    [Fact]
    public void Environment_variables_win_over_a_dvprofile_file_and_the_default_profile()
    {
        _store.Add(new Profile("dev", EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com")));
        _store.SetDefault("dev");
        LocalProfileFile.Write(_work, "someone-elses-profile");
        SetAll();

        Assert.Null(Resolve()?.Profile);
    }

    [Fact]
    public void Every_missing_variable_is_named()
    {
        _variables["DV_ENVIRONMENT_URL"] = "https://fabrikam.crm.dynamics.com";
        _variables["DV_CLIENT_ID"] = OwnApp;
        _variables["DV_CLIENT_SECRET"] = " ";

        var ex = Assert.Throws<ConfigurationException>(() => Resolve());

        Assert.Equal(["DV_TENANT_ID", "DV_CLIENT_SECRET"], ex.Variables);
        Assert.Contains("missing: DV_TENANT_ID, DV_CLIENT_SECRET", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DV_ENVIRONMENT_URL", "http://fabrikam.crm.dynamics.com")]
    [InlineData("DV_TENANT_ID", "fabrikam.onmicrosoft.com")]
    [InlineData("DV_CLIENT_ID", "sdk-sample")]
    [InlineData("DV_CLIENT_ID", "51f81489-12ee-4a9e-aaae-a2591f45987d")]
    [InlineData("DV_CLIENT_ID", "fabrikam-app")]
    public void An_invalid_variable_is_named(string name, string value)
    {
        SetAll();
        _variables[name] = value;

        var ex = Assert.Throws<ConfigurationException>(() => Resolve());

        Assert.Equal([name], ex.Variables);
    }

    [Fact]
    public void A_service_connection_replaces_the_client_secret()
    {
        SetServiceConnection();

        Assert.Equal(new ProfileAuth(AuthMode.ServiceConnection, new Guid(OwnApp), new Guid(Tenant)), Resolve()?.Auth);
    }

    [Fact]
    public void A_service_connection_and_a_client_secret_are_a_conflict()
    {
        SetServiceConnection();
        _variables["DV_CLIENT_SECRET"] = "not-a-real-secret";

        var ex = Assert.Throws<ConfigurationException>(() => Resolve());

        Assert.Equal(["DV_CLIENT_SECRET", "DV_SERVICE_CONNECTION_ID"], ex.Variables);
    }

    [Theory]
    [InlineData("SYSTEM_ACCESSTOKEN", "SYSTEM_ACCESSTOKEN: $(System.AccessToken)")]
    [InlineData("SYSTEM_OIDCREQUESTURI", "SYSTEM_OIDCREQUESTURI: $(System.OidcRequestUri)")]
    public void A_missing_pipeline_variable_is_named_with_its_mapping(string name, string mapping)
    {
        SetServiceConnection();
        _variables.Remove(name);

        var ex = Assert.Throws<ConfigurationException>(() => Resolve());

        Assert.Equal([name], ex.Variables);
        Assert.EndsWith(mapping, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DV_SERVICE_CONNECTION_ID", "my-connection")]
    [InlineData("SYSTEM_OIDCREQUESTURI", "http://dev.azure.com/contoso")]
    [InlineData("SYSTEM_OIDCREQUESTURI", "$(System.OidcRequestUri)")]
    public void An_invalid_service_connection_variable_is_named(string name, string value)
    {
        SetServiceConnection();
        _variables[name] = value;

        Assert.Equal([name], Assert.Throws<ConfigurationException>(() => Resolve()).Variables);
    }

    [Theory]
    [InlineData("dev", null)]
    [InlineData(null, "dev")]
    public void Selecting_a_profile_as_well_is_a_conflict(string? option, string? dvProfile)
    {
        SetAll();

        var ex = Assert.Throws<ConfigurationException>(() => Resolve(option, dvProfile));

        Assert.Equal(["DV_ENVIRONMENT_URL"], ex.Variables);
    }

    private void SetServiceConnection()
    {
        SetAll();
        _variables.Remove("DV_CLIENT_SECRET");
        _variables["DV_SERVICE_CONNECTION_ID"] = "66666666-6666-6666-6666-666666666666";
        _variables["SYSTEM_ACCESSTOKEN"] = "job-token";
        _variables["SYSTEM_OIDCREQUESTURI"] = "https://dev.azure.com/contoso/_apis/distributedtask/oidctoken";
    }

    private void SetAll()
    {
        _variables["DV_ENVIRONMENT_URL"] = "https://fabrikam.crm.dynamics.com";
        _variables["DV_TENANT_ID"] = Tenant;
        _variables["DV_CLIENT_ID"] = OwnApp;
        _variables["DV_CLIENT_SECRET"] = "not-a-real-secret";
    }

    private ConnectionTarget? Resolve(string? option = null, string? dvProfile = null) =>
        new ConnectionTargetResolver(new ProfileResolver(_store), new EnvironmentVariables(_variables.GetValueOrDefault))
            .Resolve(new ProfileSelection(option, dvProfile, _work));
}
