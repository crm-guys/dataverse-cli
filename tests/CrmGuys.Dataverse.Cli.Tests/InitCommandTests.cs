using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Profiles;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class InitCommandTests : IDisposable
{
    private const string Contoso = "https://contoso.crm4.dynamics.com";

    private static readonly string[] SignIn = ["--client-id", "sdk-sample", "--tenant", DvHarness.Tenant];

    private readonly DvHarness _dv = new();

    public void Dispose() => _dv.Dispose();

    private static string Publisher =>
        $$"""{ "publisherid": "{{PublisherId}}", "uniquename": "contoso", "friendlyname": "Contoso", "customizationprefix": "cts", "customizationoptionvalueprefix": 12345 }""";

    [Fact]
    public async Task Options_alone_set_up_a_profile_with_a_new_publisher_and_solution()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.Created, Publisher)
            .Respond(HttpStatusCode.Created, Solution());

        var json = (await _dv.RunOkAsync(
        [
            "init", "dev", "-e", Contoso, "--language", "1031", .. SignIn,
            "--publisher", "contoso", "--publisher-display-name", "Contoso", "--publisher-prefix", "cts",
            "--solution", "contoso_core", "--solution-display-name", "Contoso Core", "--local", "--json",
        ])).Json();

        Assert.True(json.GetProperty("createdProfile").GetBoolean());
        Assert.True(json.GetProperty("signedIn").GetBoolean());
        Assert.True(json.GetProperty("createdPublisher").GetBoolean());
        Assert.True(json.GetProperty("createdSolution").GetBoolean());
        Assert.True(json.GetProperty("isDefault").GetBoolean());
        var profile = new ProfileStore(_dv.Home).Get("dev");
        Assert.Equal(1031, profile.Language);
        Assert.Equal("contoso_core", profile.Solution!.UniqueName);
        Assert.Equal("cts", profile.Publisher!.Prefix);
        Assert.NotNull(profile.Auth);
        Assert.Equal("dev", File.ReadAllText(Path.Combine(_dv.WorkingDirectory, ".dvprofile")).Trim());
        var publisher = JsonDocument.Parse(_dv.Http.Requests[2].Body!).RootElement;
        Assert.Equal("cts", publisher.GetProperty("customizationprefix").GetString());
        Assert.Equal(
            $"/publishers({PublisherId})",
            JsonDocument.Parse(_dv.Http.Requests[3].Body!).RootElement.GetProperty("publisherid@odata.bind").GetString());
        Assert.Empty(_dv.Prompter.Questions);
    }

    [Fact]
    public async Task Running_again_with_an_existing_solution_changes_nothing_in_dataverse()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Solution()));
        await _dv.RunOkAsync(["init", "dev", "-e", Contoso, .. SignIn, "--solution", "contoso_core"]);
        _dv.Http.Respond(HttpStatusCode.OK, Page(Solution()));

        var json = (await _dv.RunOkAsync("init", "dev", "--json")).Json();

        Assert.False(json.GetProperty("createdProfile").GetBoolean());
        Assert.False(json.GetProperty("signedIn").GetBoolean());
        Assert.False(json.GetProperty("createdSolution").GetBoolean());
        Assert.Single(_dv.Identity.SignIns);
        Assert.All(_dv.Http.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task An_existing_solution_brings_its_publisher()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Solution()));

        await _dv.RunOkAsync(["init", "dev", "-e", Contoso, .. SignIn, "--solution", "contoso_core"]);

        Assert.Equal("contoso", new ProfileStore(_dv.Home).Get("dev").Publisher!.UniqueName);
        Assert.Single(_dv.Http.Requests);
    }

    [Fact]
    public async Task A_solution_of_another_publisher_is_refused()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Solution()));

        var result = await _dv.RunAsync(["init", "dev", "-e", Contoso, .. SignIn, "--solution", "contoso_core", "--publisher", "fabrikam"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("belongs to publisher 'contoso'", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_publisher_needs_the_values_to_create_it()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page()).Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync(["init", "dev", "-e", Contoso, .. SignIn, "--publisher", "contoso", "--solution", "contoso_core", "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--publisher-display-name", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--environment", "init", "dev")]
    [InlineData("<name>", "init", "-e", Contoso)]
    public async Task Missing_values_are_usage_errors_where_nobody_can_answer(string named, params string[] args)
    {
        var result = await _dv.RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains(named, result.Error, StringComparison.Ordinal);
        Assert.Empty(new ProfileStore(_dv.Home).List());
    }

    [Fact]
    public async Task A_profile_of_another_environment_is_refused()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", "https://fabrikam.crm.dynamics.com");

        var result = await _dv.RunAsync("init", "dev", "-e", Contoso);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("works with https://fabrikam.crm.dynamics.com", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_without_a_profile_cannot_set_one_up()
    {
        _dv.EnvironmentVariables["DV_ENVIRONMENT_URL"] = Contoso;

        var result = await _dv.RunAsync("init", "dev", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("configuration", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task On_a_terminal_missing_values_are_asked_for()
    {
        _dv.Prompter.Answer(Contoso, "", "", "contoso", "contoso_core");
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Publisher))
            .Respond(HttpStatusCode.OK, Page(Solution()));

        var json = (await _dv.RunOkAsync("init", "--tenant", DvHarness.Tenant, "--json")).Json();

        Assert.Equal("contoso", json.GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal(5, _dv.Prompter.Questions.Count);
        Assert.Contains("sdk-sample", _dv.Prompter.Questions[2], StringComparison.Ordinal);
        var profile = new ProfileStore(_dv.Home).Get("contoso");
        Assert.Equal("contoso_core", profile.Solution!.UniqueName);
        Assert.Equal("51f81489-12ee-4a9e-aaae-a2591f45987d", profile.Auth!.ClientId.ToString());
    }

    [Fact]
    public async Task On_a_terminal_a_new_publisher_and_solution_can_be_created()
    {
        _dv.Prompter.Answer(Contoso, "dev", "", "Create a new one", "contoso", "Contoso", "cts", "contoso_core", "Contoso Core");
        _dv.Http
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.Created, Publisher)
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.Created, Solution());

        var json = (await _dv.RunOkAsync("init", "--tenant", DvHarness.Tenant, "--json")).Json();

        Assert.True(json.GetProperty("createdPublisher").GetBoolean());
        Assert.True(json.GetProperty("createdSolution").GetBoolean());
        Assert.Equal("contoso_core", new ProfileStore(_dv.Home).Get("dev").Solution!.UniqueName);
    }

    [Fact]
    public async Task Help_lists_every_step_as_an_option()
    {
        var help = (await _dv.RunOkAsync("init", "--help")).Output;

        foreach (var option in new[] { "--environment", "--language", "--client-id", "--mode", "--publisher", "--publisher-prefix", "--solution", "--solution-display-name", "--default", "--local" })
        {
            Assert.Contains(option, help, StringComparison.Ordinal);
        }
    }
}
