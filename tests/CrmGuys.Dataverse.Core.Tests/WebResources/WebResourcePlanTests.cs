using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Core.Tests.WebResources;

public sealed class WebResourcePlanTests
{
    [Fact]
    public void More_writes_than_a_change_set_holds_are_split_in_order()
    {
        var sets = Plan(1001, "YQ==").ChangeSets();

        Assert.Equal([1000, 1], sets.Select(s => s.Count));
        Assert.Equal("create web resource 'cts_/1000.js'", sets[1][0].Description);
    }

    [Fact]
    public void More_content_than_a_request_holds_is_split()
    {
        var sets = Plan(3, new string('A', 30 * 1024 * 1024)).ChangeSets();

        Assert.Equal([2, 1], sets.Select(s => s.Count));
    }

    [Fact]
    public void A_single_file_above_the_limit_goes_alone()
    {
        var sets = Plan(2, new string('A', 65 * 1024 * 1024)).ChangeSets();

        Assert.Equal([1, 1], sets.Select(s => s.Count));
    }

    private static WebResourcePlan Plan(int files, string content) => WebResourcePlan.Create(
        [.. Enumerable.Range(0, files).Select(i => new LoadedWebResource(new WebResourceFile { Name = $"cts_/{i}.js", Path = $"{i}.js", Type = 3 }, content))],
        new WebResourceState(
            SchemaFixtures.Solution,
            new Dictionary<string, WebResourceVersion>(),
            new Dictionary<string, WebResourceVersion>(),
            new Dictionary<Guid, (string Name, bool IsManaged)>()),
        default);
}
