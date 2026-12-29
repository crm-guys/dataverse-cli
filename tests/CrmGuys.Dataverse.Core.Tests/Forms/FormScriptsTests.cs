using System.Xml.Linq;
using CrmGuys.Dataverse.Core.Forms;

namespace CrmGuys.Dataverse.Core.Tests.Forms;

public sealed class FormScriptsTests
{
    private const string Script = "cts_/scripts/account.js";

    private static FormHandler OnLoad(string function = "Contoso.Account.onLoad") => new(FormEvent.OnLoad, function);

    private static FormHandler OnChange(string column) => new(FormEvent.OnChange, "Contoso.Account.onChange") { Column = column };

    private static FormHandler OnTab(string tab) => new(FormEvent.TabStateChange, "Contoso.Account.onTab") { Tab = tab };

    // the IDs are random
    private static string WithoutIds(FormScripts scripts)
    {
        var form = XElement.Parse(scripts.ToXml(), LoadOptions.PreserveWhitespace);
        foreach (var id in form.Descendants().Attributes().Where(a => a.Name.LocalName is "libraryUniqueId" or "handlerUniqueId").ToList())
        {
            Assert.True(Guid.TryParseExact(id.Value, "B", out _), id.Value);
            id.Remove();
        }

        return form.ToString(SaveOptions.DisableFormatting);
    }

    [Fact]
    public void Unchanged_xml_is_written_as_it_was_read()
    {
        const string Xml = """<form showImage="true"><tabs><tab name="a &amp; b"><labels><label description="Größe&#xA;&lt;x&gt;" languagecode="1031" /></labels></tab></tabs> <!-- kept --><p xmlns:x="urn:x" x:y="1"></p></form>""";

        Assert.Equal(Xml, new FormScripts(Xml).ToXml());
    }

    [Fact]
    public void A_script_is_added_after_the_others_or_before_them()
    {
        var scripts = new FormScripts("""<form><tabs /><formLibraries><Library name="b.js" libraryUniqueId="{00000000-0000-0000-0000-000000000001}" /></formLibraries></form>""");

        scripts.AddLibrary("c.js", first: false);
        scripts.AddLibrary("a.js", first: true);

        Assert.Equal(["a.js", "b.js", "c.js"], scripts.Libraries);
        Assert.Equal(1, scripts.PositionOf("B.js"));
        Assert.Equal(-1, scripts.PositionOf("d.js"));
    }

    [Fact]
    public void The_first_script_and_handler_bring_their_lists()
    {
        var scripts = new FormScripts("<form><tabs /></form>");

        scripts.AddLibrary(Script, first: false);
        scripts.AddHandler(Script, OnLoad() with { Parameters = "'a', 5" });

        Assert.Equal(
            $"""<form><tabs /><formLibraries><Library name="{Script}" /></formLibraries>"""
                + """<events><event name="onload" application="false" active="false"><Handlers>"""
                + $"""<Handler functionName="Contoso.Account.onLoad" libraryName="{Script}" enabled="true" parameters="'a', 5" passExecutionContext="true" />"""
                + "</Handlers></event></events></form>",
            WithoutIds(scripts));
    }

    [Fact]
    public void A_handler_goes_behind_the_others_and_next_to_the_internal_ones()
    {
        const string Xml = """
            <form><events><event name="onload" application="true" active="true">
            <InternalHandlers><Handler functionName="M.onload" libraryName="m.js" handlerUniqueId="1" enabled="true" /></InternalHandlers>
            <Handlers><Handler functionName="A.first" libraryName="a.js" handlerUniqueId="2" enabled="true" /></Handlers>
            </event></events></form>
            """;
        var scripts = new FormScripts(Xml);

        scripts.AddHandler(Script, OnLoad());

        var onLoad = Assert.Single(XElement.Parse(scripts.ToXml()).Descendants("event"));
        Assert.Equal("true", (string?)onLoad.Attribute("active"));
        Assert.Equal(["M.onload"], onLoad.Element("InternalHandlers")!.Elements().Select(h => (string?)h.Attribute("functionName")));
        Assert.Equal(["A.first", "Contoso.Account.onLoad"], onLoad.Element("Handlers")!.Elements().Select(h => (string?)h.Attribute("functionName")));
    }

    [Fact]
    public void An_event_with_internal_handlers_only_gets_a_list_of_its_own()
    {
        var scripts = new FormScripts("""<form><events><event name="onsave"><InternalHandlers><Handler functionName="M.onsave" libraryName="m.js" /></InternalHandlers></event></events></form>""");
        var handler = new FormHandler(FormEvent.OnSave, "Contoso.Account.onSave");

        scripts.AddHandler(Script, handler);
        Assert.Single(XElement.Parse(scripts.ToXml()).Descendants("Handlers"));

        scripts.RemoveHandler(Script, handler);
        Assert.Equal(
            """<form><events><event name="onsave"><InternalHandlers><Handler functionName="M.onsave" libraryName="m.js" /></InternalHandlers></event></events></form>""",
            scripts.ToXml());
    }

    [Fact]
    public void Change_events_are_kept_apart_by_column()
    {
        var scripts = new FormScripts("<form><tabs /></form>");

        scripts.AddHandler(Script, OnChange("name"));

        Assert.Empty(scripts.CompareHandler(Script, OnChange("name"))!);
        Assert.Null(scripts.CompareHandler(Script, OnChange("telephone1")));
        Assert.Null(scripts.CompareHandler(Script, new FormHandler(FormEvent.OnLoad, "Contoso.Account.onChange")));
        scripts.AddHandler(Script, OnChange("telephone1"));
        Assert.Equal(["name", "telephone1"], XElement.Parse(scripts.ToXml()).Descendants("event").Select(e => (string?)e.Attribute("attribute")));
    }

    [Fact]
    public void Tab_events_belong_to_their_tab()
    {
        const string Xml = """<form><tabs><tab name="general"><columns /></tab><tab name="details"><columns /></tab></tabs></form>""";
        var scripts = new FormScripts(Xml);

        scripts.AddHandler(Script, OnTab("details"));

        Assert.Equal(["general", "details"], scripts.Tabs);
        var tabs = XElement.Parse(scripts.ToXml()).Descendants("tab").ToList();
        Assert.Null(tabs[0].Element("events"));
        Assert.Equal("tabstatechange", (string?)tabs[1].Element("events")!.Element("event")!.Attribute("name"));
        Assert.Null(scripts.CompareHandler(Script, OnTab("general")));
        Assert.Null(scripts.CompareHandler(Script, OnTab("missing")));

        Assert.True(scripts.RemoveHandler(Script, OnTab("details")));
        Assert.Equal(Xml, scripts.ToXml());
    }

    [Fact]
    public void A_tab_without_a_name_is_found_by_its_id()
    {
        const string Id = "{70e7628e-881c-4ccf-b18f-c5a53ed95dc6}";
        var scripts = new FormScripts($"""<form><tabs><tab id="{Id}"><labels><label description="General" languagecode="1033" /></labels></tab></tabs></form>""");

        Assert.Equal([$"{Id} ('General')"], scripts.Tabs);
        Assert.False(scripts.HasTab("General"));
        Assert.True(scripts.HasTab(Id));
        scripts.AddHandler(Script, OnTab(Id));
        Assert.Empty(scripts.CompareHandler(Script, OnTab(Id.ToUpperInvariant().Trim('{', '}')))!);
    }

    [Theory]
    [InlineData("""enabled="true" passExecutionContext="true" """, "")]
    [InlineData("""enabled="true" parameters="" passExecutionContext="true" """, "")]
    [InlineData("""passExecutionContext="true" """, "")]
    [InlineData("""enabled="true" """, "passExecutionContext")]
    [InlineData("""enabled="false" parameters="1" passExecutionContext="false" """, "enabled,passExecutionContext,parameters")]
    public void An_existing_handler_is_compared_with_the_wanted_settings(string attributes, string differences)
    {
        var scripts = new FormScripts(
            $"""<form><events><event name="onload"><Handlers><Handler functionName="Contoso.Account.onLoad" libraryName="CTS_/scripts/account.js" {attributes}/></Handlers></event></events></form>""");

        Assert.Equal(differences, string.Join(',', scripts.CompareHandler(Script, OnLoad())!));
        Assert.Null(scripts.CompareHandler(Script, OnLoad("contoso.account.onload")));
    }

    [Fact]
    public void Removing_the_last_script_and_handler_leaves_no_empty_lists()
    {
        const string Xml = "<form><tabs /></form>";
        var scripts = new FormScripts(Xml);
        scripts.AddLibrary(Script, first: false);
        scripts.AddHandler(Script, OnLoad());

        Assert.False(scripts.RemoveHandler(Script, OnLoad("Contoso.Account.other")));
        Assert.True(scripts.RemoveHandler(Script, OnLoad()));
        Assert.False(scripts.RemoveHandler(Script, OnLoad()));
        Assert.True(scripts.RemoveLibrary(Script));
        Assert.False(scripts.RemoveLibrary(Script));
        Assert.Equal(Xml, scripts.ToXml());
    }

    [Fact]
    public void Removing_keeps_the_other_scripts_and_handlers()
    {
        var scripts = new FormScripts("<form><tabs /></form>");
        scripts.AddLibrary("a.js", first: false);
        scripts.AddLibrary(Script, first: false);
        scripts.AddHandler("a.js", OnLoad());
        scripts.AddHandler(Script, OnLoad());

        scripts.RemoveHandler(Script, OnLoad());
        scripts.RemoveLibrary(Script);

        Assert.Equal(["a.js"], scripts.Libraries);
        Assert.Equal(["Contoso.Account.onLoad (onload)"], scripts.HandlersOf("a.js"));
        Assert.Empty(scripts.HandlersOf(Script));
    }

    [Theory]
    [InlineData("name", true)]
    [InlineData("ownerid", true)]
    [InlineData("firstname", true)]
    [InlineData("address1_city", true)]
    [InlineData("parentaccountid", true)]
    [InlineData("address2_city", false)]
    [InlineData("nmae", false)]
    public void A_column_is_on_the_form_through_a_control_a_part_of_one_or_hidden(string column, bool expected)
    {
        var scripts = new FormScripts("""
            <form><hiddencontrols><data id="parentaccountid" datafieldname="parentaccountid" /></hiddencontrols>
            <tabs><tab><control id="name" datafieldname="name" /><control id="fullname" datafieldname="fullname" />
            <control id="address1_composite" datafieldname="address1_composite" /><control id="Subgrid" /></tab></tabs>
            <header><control id="header_ownerid" datafieldname="ownerid" /></header></form>
            """);

        Assert.Equal(expected, scripts.HasColumn(column));
    }
}
