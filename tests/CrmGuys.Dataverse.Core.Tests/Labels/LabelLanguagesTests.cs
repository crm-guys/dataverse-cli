using System.Net;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Labels;

public sealed class LabelLanguagesTests : IDisposable
{
    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Without_a_default_language_the_text_is_in_the_base_language()
    {
        var label = new LabelLanguages(1033, [1033, 1031], null).Resolve(LabelText.Parse("Project|1031=Projekt"), "display name");

        Assert.Equal(new Dictionary<int, string> { [1031] = "Projekt", [1033] = "Project" }, label.Texts);
    }

    [Fact]
    public void A_default_language_puts_the_text_in_that_language()
    {
        var label = new LabelLanguages(1033, [1033, 1031], 1031).Resolve(LabelText.Parse("Projekt|1033=Project"), "display name");

        Assert.Equal(new Dictionary<int, string> { [1031] = "Projekt", [1033] = "Project" }, label.Texts);
    }

    [Fact]
    public void A_label_without_the_base_language_is_refused()
    {
        var languages = new LabelLanguages(1033, [1033, 1031], 1031);

        var ex = Assert.Throws<InputException>(() => languages.Resolve(LabelText.Parse("Projekt"), "display name"));

        Assert.Contains("|1033=", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_may_leave_out_the_base_language()
    {
        var label = new LabelLanguages(1033, [1033, 1031], 1031).ResolveChange(LabelText.Parse("Projekt"), "display name");

        Assert.Equal(new Dictionary<int, string> { [1031] = "Projekt" }, label.Texts);
    }

    [Fact]
    public void A_change_in_a_language_that_is_not_provisioned_is_refused()
    {
        var languages = new LabelLanguages(1033, [1033, 1031], null);

        var ex = Assert.Throws<InputException>(() => languages.ResolveChange(LabelText.Parse("Project|1036=Projet"), "display name"));

        Assert.Contains("1036, which is not provisioned", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_language_that_is_not_provisioned_is_refused()
    {
        var languages = new LabelLanguages(1033, [1033], null);

        var ex = Assert.Throws<InputException>(() => languages.Resolve(LabelText.Parse("Project|1031=Projekt"), "display name"));

        Assert.Contains("1031", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_translation_in_the_default_language_is_refused()
    {
        var languages = new LabelLanguages(1033, [1033, 1031], null);

        Assert.Throws<InputException>(() => languages.Resolve(LabelText.Parse("Project|1033=Other"), "display name"));
    }

    [Fact]
    public void A_default_language_that_is_not_provisioned_is_refused() =>
        Assert.Throws<InputException>(() => new LabelLanguages(1033, [1033], 1036));

    [Fact]
    public void The_label_metadata_lists_one_localized_label_per_language()
    {
        var metadata = new LabelLanguages(1033, [1033, 1031], null).Resolve(LabelText.Parse("Project|1031=Projekt"), "x").ToMetadata();

        var labels = Assert.IsType<List<Dictionary<string, object?>>>(metadata["LocalizedLabels"]);
        Assert.Equal(2, labels.Count);
        Assert.Contains(labels, l => (string?)l["Label"] == "Projekt" && (int?)l["LanguageCode"] == 1031);
    }

    [Fact]
    public async Task Load_reads_the_base_and_provisioned_languages()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, """{ "value": [ { "languagecode": 1031 } ] }""")
            .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [ 1031, 1033 ] }""");

        var languages = await LabelLanguages.LoadAsync(_api.CreateClient(), null, Ct);

        Assert.Equal(1031, languages.BaseLanguage);
        Assert.Equal(1031, languages.DefaultLanguage);
        Assert.Equal([1031, 1033], languages.Provisioned);
        Assert.EndsWith("organizations?$select=languagecode", _api.Handler.Requests[0].Uri.ToString(), StringComparison.Ordinal);
        Assert.EndsWith("RetrieveProvisionedLanguages()", _api.Handler.Requests[1].Uri.ToString(), StringComparison.Ordinal);
    }
}
