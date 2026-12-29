using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.SiteMaps;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.SiteMaps;

public sealed class SiteMapDocumentTests
{
    private const string Xml =
        """<SiteMap><Area Id="sales"><Group Id="people"><SubArea Id="account" Entity="account" /><SubArea Id="contact" Entity="contact" /><SubArea Id="lead" Entity="lead" /></Group><Group Id="more" /></Area><Area Id="service" /></SiteMap>""";

    private static readonly LabelLanguages Languages = new(1033, [1031], null);

    private static Label Title(string text) => Languages.ResolveChange(LabelText.Parse(text), "title");

    // the IDs in the order of the document, with the subareas of a group in parentheses
    private static string Order(SiteMapDocument document) => string.Join(
        " | ", document.Read([], false).Select(a => $"{a.Id}: {string.Join(", ", a.Entries!.Select(g => $"{g.Id}({string.Join(' ', g.Entries!.Select(s => s.Id))})"))}"));

    [Fact]
    public void Unchanged_xml_is_written_as_it_was_read()
    {
        const string Kept = """<SiteMap IntroducedVersion="7.0.0.0"><Area Id="a" ResourceId="x"> <!-- kept --><IsVisible settings="s" /><Titles><Title LCID="1031" Title="Größe &amp; mehr" /></Titles></Area></SiteMap>""";

        Assert.Equal(Kept, new SiteMapDocument(Kept).ToXml());
    }

    [Fact]
    public void Entries_are_read_with_the_title_in_the_preferred_language_and_what_they_open()
    {
        var document = new SiteMapDocument(
            """
            <SiteMap><Area Id="a"><Titles><Title LCID="1025" Title="Arabic" /><Title LCID="1031" Title="Vertrieb" /></Titles><Group Id="g" Title="Old style">
            <SubArea Id="s1" Entity="account" Url="/_root/homepage.aspx" /><SubArea Id="s2" Url="/workplace/home_dashboards.aspx" DefaultDashboard="{6E00802F-8C73-DF11-986C-00155D2E3002}" />
            <SubArea Id="s3" Url="$webresource:cts_/a.html?data=1" /><SubArea Id="s4" Url="/main.aspx?pagetype=control" /><SubArea Id="s5" /></Group></Area></SiteMap>
            """);

        var area = Assert.Single(document.Read([1033, 1031], allLanguages: true));

        Assert.Equal("Vertrieb", area.Title);
        Assert.Equal([1025, 1031], area.Titles!.Keys);
        var group = Assert.Single(area.Entries!);
        Assert.Equal("Old style", group.Title);
        Assert.Equal(
            [
                new SiteMapTarget(SiteMapTargetKind.Table, "account"),
                new SiteMapTarget(SiteMapTargetKind.Dashboard, "6e00802f-8c73-df11-986c-00155d2e3002"),
                new SiteMapTarget(SiteMapTargetKind.WebResource, "cts_/a.html?data=1"),
                new SiteMapTarget(SiteMapTargetKind.Url, "/main.aspx?pagetype=control"),
                null,
            ],
            group.Entries!.Select(s => s.Target));
        Assert.All(group.Entries!, s => Assert.Null(s.Entries));
        Assert.Equal("Arabic", document.Read([], allLanguages: false)[0].Title);
        Assert.Null(document.Read([], allLanguages: false)[0].Titles);
    }

    [Fact]
    public void Added_entries_get_the_attributes_of_the_app_designer()
    {
        const string Client = """Client="All,Outlook,OutlookLaptopClient,OutlookWorkstationClient,Web" AvailableOffline="true" PassParams="false" Sku="All,OnPremise,Live,SPLA" """;
        var document = new SiteMapDocument("<SiteMap />");

        document.Add(SiteMapEntryKind.Area, "a", Title("Sales|1031=Vertrieb"), null, new SiteMapPosition());
        document.Add(SiteMapEntryKind.Group, "g", null, null, new SiteMapPosition { Into = "A" });
        document.Add(SiteMapEntryKind.Subarea, "s1", null, new SiteMapTarget(SiteMapTargetKind.Table, "account"), new SiteMapPosition { Into = "g" });
        document.Add(SiteMapEntryKind.Subarea, "s2", null, new SiteMapTarget(SiteMapTargetKind.Url, "https://contoso.com/?a=1&b=2"), new SiteMapPosition { Into = "g" });
        document.Add(SiteMapEntryKind.Subarea, "s3", null, new SiteMapTarget(SiteMapTargetKind.WebResource, "cts_/a.html"), new SiteMapPosition { Before = "s2" });
        document.Add(SiteMapEntryKind.Subarea, "s4", null, new SiteMapTarget(SiteMapTargetKind.Dashboard, "id"), new SiteMapPosition { After = "s1" });

        Assert.Equal(
            """<SiteMap><Area Id="a" ShowGroups="true"><Titles><Title LCID="1031" Title="Vertrieb" /><Title LCID="1033" Title="Sales" /></Titles>"""
                + """<Group Id="g" IsProfile="false">"""
                + $"""<SubArea Id="s1" Entity="account" {Client}/>"""
                + $"""<SubArea Id="s4" Url="/workplace/home_dashboards.aspx" DefaultDashboard="id" {Client}/>"""
                + $"""<SubArea Id="s3" Url="$webresource:cts_/a.html" {Client}/>"""
                + $"""<SubArea Id="s2" Url="https://contoso.com/?a=1&amp;b=2" {Client}/>"""
                + "</Group></Area></SiteMap>",
            document.ToXml());
    }

    [Theory]
    [InlineData("lead", null, "account", null, "sales: people(lead account contact), more() | service: ")]
    [InlineData("account", null, null, "contact", "sales: people(contact account lead), more() | service: ")]
    [InlineData("account", "people", null, null, "sales: people(contact lead account), more() | service: ")]
    [InlineData("contact,account", "more", null, null, "sales: people(lead), more(contact account) | service: ")]
    [InlineData("lead,contact", null, null, "account", "sales: people(account lead contact), more() | service: ")]
    [InlineData("lead,contact,account", "people", null, null, "sales: people(lead contact account), more() | service: ")]
    [InlineData("people", "service", null, null, "sales: more() | service: people(account contact lead)")]
    [InlineData("service", null, "sales", null, "service:  | sales: people(account contact lead), more()")]
    public void Entries_move_to_the_place_and_order_asked_for(string ids, string? into, string? before, string? after, string expected)
    {
        var document = new SiteMapDocument(Xml);

        var moved = document.Move(ids.Split(','), new SiteMapPosition { Into = into, Before = before, After = after });

        Assert.Equal(ids.Split(','), moved.Select(e => e.Id));
        Assert.Equal(expected, Order(document));
    }

    [Theory]
    [InlineData("lead", "people", null, null)]
    [InlineData("account,account", null, "contact", null)]
    [InlineData("account,contact,lead", "people", null, null)]
    [InlineData("contact", null, null, "account")]
    public void Entries_that_are_in_place_do_not_count_as_moved(string ids, string? into, string? before, string? after)
    {
        var document = new SiteMapDocument(Xml);

        Assert.Empty(document.Move(ids.Split(','), new SiteMapPosition { Into = into, Before = before, After = after }));
        Assert.Equal(Xml, document.ToXml());
    }

    [Theory]
    [InlineData("account,people", "more", null, "Move only entries of one level at a time: subarea 'account' and group 'people' are of different levels.")]
    [InlineData("account", "sales", null, "The subarea goes into a group, but area 'sales' is none.")]
    [InlineData("people", "more", null, "The group goes into an area, but group 'more' is none.")]
    [InlineData("sales", "service", null, "An area goes next to another area, not into an entry.")]
    [InlineData("account", null, "people", "The subarea cannot go next to group 'people': name another subarea.")]
    [InlineData("account", null, "account", "The subarea 'account' cannot go next to itself.")]
    public void A_place_that_does_not_suit_the_entry_is_refused(string ids, string? into, string? before, string message)
    {
        var error = Assert.Throws<InputException>(
            () => new SiteMapDocument(Xml).Move(ids.Split(','), new SiteMapPosition { Into = into, Before = before }));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void Unknown_and_ambiguous_entries_are_refused()
    {
        var document = new SiteMapDocument("""<SiteMap><Area Id="a"><Group Id="goals" /><Group Id="Goals" /></Area></SiteMap>""");

        Assert.Contains("no entry 'x'", Assert.Throws<DataverseException>(() => document.Remove("x")).Message, StringComparison.Ordinal);
        Assert.Contains("2 entries with the ID 'goals'", Assert.Throws<SchemaConflictException>(() => document.Remove("goals")).Message, StringComparison.Ordinal);
        Assert.Null(document.Find("x"));
    }

    [Fact]
    public void A_title_changes_only_the_languages_it_names_and_goes_after_a_condition()
    {
        var document = new SiteMapDocument(
            """<SiteMap><Area Id="a"><Titles><Title LCID="1031" Title="Alt" /><Title LCID="1036" Title="Vieux" /></Titles></Area><Area Id="b"><IsVisible settings="s" /><Group Id="g" /></Area></SiteMap>""");

        Assert.False(document.HasTitle("a", Title("New|1031=Alt")));
        document.SetTitle("a", Title("New|1031=Neu"));
        document.SetTitle("b", Title("B"));

        Assert.True(document.HasTitle("a", Title("New")));
        Assert.Equal(
            """<SiteMap><Area Id="a"><Titles><Title LCID="1031" Title="Neu" /><Title LCID="1036" Title="Vieux" /><Title LCID="1033" Title="New" /></Titles></Area>"""
                + """<Area Id="b"><IsVisible settings="s" /><Titles><Title LCID="1033" Title="B" /></Titles><Group Id="g" /></Area></SiteMap>""",
            document.ToXml());
    }

    [Fact]
    public void Removing_an_entry_names_what_was_in_it()
    {
        var document = new SiteMapDocument(Xml);

        var removed = document.Remove("people");

        Assert.Equal(["group 'people'", "subarea 'account'", "subarea 'contact'", "subarea 'lead'"], removed.Select(e => e.ToString()));
        Assert.False(document.HasSubarea);
        Assert.Equal("sales: more() | service: ", Order(document));
    }

    [Theory]
    [InlineData("""<Area Id="a"><Group Id="g"><SubArea Id="s" /></Group></Area>""", true, false)]
    [InlineData("""<Area Id="a"><Group Id="g"><SubArea Id="s"><IsVisible /></SubArea></Group></Area>""", false, true)]
    [InlineData("""<Area Id="a"><Group Id="g"><IsVisible /><SubArea Id="s" /></Group></Area>""", false, true)]
    [InlineData("""<Area Id="a"><Group Id="g" /></Area>""", false, false)]
    public void A_subarea_counts_only_when_it_is_always_visible(string entries, bool hasSubarea, bool hasConditions)
    {
        var document = new SiteMapDocument($"<SiteMap>{entries}</SiteMap>");

        Assert.Equal(hasSubarea, document.HasSubarea);
        Assert.Equal(hasConditions, document.HasConditions);
    }
}
