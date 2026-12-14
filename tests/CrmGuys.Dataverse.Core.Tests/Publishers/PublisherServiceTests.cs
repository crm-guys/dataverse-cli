using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Publishers;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Publishers;

public sealed class PublisherServiceTests : IDisposable
{
    private const string ContosoJson =
        """{ "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso", "customizationprefix": "cts", "customizationoptionvalueprefix": 12345, "description": null }""";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_reads_all_publishers_ordered_by_unique_name()
    {
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "value": [ {{ContosoJson}} ] }""");

        var publishers = await new PublisherService(_api.CreateClient()).ListAsync(Ct);

        var publisher = Assert.Single(publishers);
        Assert.Equal(new Publisher(Guid.Parse("11111111-1111-1111-1111-111111111111"), "contoso", "Contoso", "cts", 12345, null), publisher);
        var query = Uri.UnescapeDataString(_api.Handler.Requests[0].Uri.Query);
        Assert.Contains("$select=publisherid,uniquename,friendlyname,customizationprefix,customizationoptionvalueprefix,description", query, StringComparison.Ordinal);
        Assert.Contains("$orderby=uniquename", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_filters_by_unique_name_with_the_literal_quoted()
    {
        _api.Handler.Respond(HttpStatusCode.OK, """{ "value": [] }""");

        var publisher = await new PublisherService(_api.CreateClient()).FindAsync("o'brien", Ct);

        Assert.Null(publisher);
        Assert.Contains("$filter=uniquename eq 'o''brien'", Uri.UnescapeDataString(_api.Handler.Requests[0].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_posts_the_values_and_returns_the_created_publisher()
    {
        _api.Handler.Respond(HttpStatusCode.Created, ContosoJson);

        var created = await new PublisherService(_api.CreateClient())
            .CreateAsync(new NewPublisher("contoso", "Contoso", "cts", 12345, "Contoso's publisher"), Ct);

        Assert.Equal("contoso", created.UniqueName);
        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/api/data/v9.2/publishers", request.Uri.AbsolutePath);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("contoso", body.RootElement.GetProperty("uniquename").GetString());
        Assert.Equal("Contoso", body.RootElement.GetProperty("friendlyname").GetString());
        Assert.Equal("cts", body.RootElement.GetProperty("customizationprefix").GetString());
        Assert.Equal(12345, body.RootElement.GetProperty("customizationoptionvalueprefix").GetInt32());
        Assert.Equal("Contoso's publisher", body.RootElement.GetProperty("description").GetString());
    }

    [Fact]
    public async Task Create_derives_the_option_value_prefix_when_none_is_given()
    {
        _api.Handler.Respond(HttpStatusCode.Created, ContosoJson);

        await new PublisherService(_api.CreateClient()).CreateAsync(new NewPublisher("contoso", "Contoso", "cts"), Ct);

        using var body = JsonDocument.Parse(_api.Handler.Requests[0].Body!);
        Assert.Equal(PublisherRules.DefaultOptionValuePrefix("cts"), body.RootElement.GetProperty("customizationoptionvalueprefix").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("description", out _));
    }

    [Theory]
    [InlineData("1contoso", "Contoso", "cts", null)]
    [InlineData("con-toso", "Contoso", "cts", null)]
    [InlineData("contoso", " ", "cts", null)]
    [InlineData("contoso", "Contoso", "c", null)]
    [InlineData("contoso", "Contoso", "CTS", null)]
    [InlineData("contoso", "Contoso", "toolongpfx", null)]
    [InlineData("contoso", "Contoso", "mscrmx", null)]
    [InlineData("contoso", "Contoso", "1ab", null)]
    [InlineData("contoso", "Contoso", "cts", 9999)]
    [InlineData("contoso", "Contoso", "cts", 100000)]
    public async Task Create_rejects_invalid_values_without_sending_anything(string uniqueName, string displayName, string prefix, int? optionValuePrefix)
    {
        var service = new PublisherService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.CreateAsync(new NewPublisher(uniqueName, displayName, prefix, optionValuePrefix), Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Theory]
    [InlineData("cts")]
    [InlineData("ab")]
    [InlineData("abcdefg8")]
    public void The_derived_option_value_prefix_is_stable_and_in_range(string prefix)
    {
        var value = PublisherRules.DefaultOptionValuePrefix(prefix);

        Assert.InRange(value, PublisherRules.MinOptionValuePrefix, PublisherRules.MaxOptionValuePrefix);
        Assert.Equal(value, PublisherRules.DefaultOptionValuePrefix(prefix));
    }

    [Fact]
    public void Different_prefixes_usually_derive_different_option_value_prefixes()
    {
        Assert.NotEqual(PublisherRules.DefaultOptionValuePrefix("cts"), PublisherRules.DefaultOptionValuePrefix("fab"));
    }
}
