using CrmGuys.Dataverse.Core.TypeScript;

namespace CrmGuys.Dataverse.Core.Tests.TypeScript;

public sealed class TypeScriptGeneratorTests
{
    private static readonly Guid MainForm = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid QuickForm = Guid.Parse("10000000-0000-0000-0000-000000000002");

    private static TableModel Account { get; } = new(
        "account",
        "Account",
        "accounts",
        "accountid",
        true,
        [
            new("accountid", "string", ColumnKind.Id, null, true, false),
            new("name", "string", ColumnKind.Plain, null, true, true),
            new("revenue", "number", ColumnKind.Money, null, true, true),
            new("rate", "any", ColumnKind.Decimal, null, true, true),
            new("industrycode", "account_industrycode", ColumnKind.Choice, null, true, true),
            new("donotphone", "boolean", ColumnKind.Plain, null, true, true),
            new("openedon", "Date", ColumnKind.Plain, null, true, true),
            new("primarycontactid", "string", ColumnKind.Lookup, ["contact"], true, true),
            new("ownerid", "string", ColumnKind.Lookup, ["systemuser", "team"], true, true),
        ],
        [new("account_industrycode", [("Retail", 1), ("Retail_2", 2)])],
        [
            new("contact_customer_accounts", "accountid", "contacts", "Contact", "contact_customer_accounts", false),
            new("account_primary_contact", "primarycontactid", "contacts", "Contact", "primarycontactid", true),
            new("owner_accounts", "ownerid", "teams", "Team", "ownerid", true),
            new("owner_accounts", "ownerid", "systemusers", "SystemUser", "ownerid", true),
        ]);

    private static TableModel Contact { get; } = Empty("contact", "Contact");

    [Fact]
    public void Writes_a_table_as_XrmDefinitelyTyped_does()
    {
        var files = Generate([Account, Contact, Empty("systemuser", "SystemUser"), Empty("team", "Team")]);

        Assert.Equal(
            """
            declare namespace XDT {
              interface Account_Base extends WebEntity {
                accountid?: string | null;
                donotphone?: boolean | null;
                industrycode?: account_industrycode | null;
                name?: string | null;
                openedon?: Date | null;
                rate?: number | null;
                revenue?: number | null;
                transactioncurrencyid_guid?: string | null;
              }
              interface Account_Relationships {
                contact_customer_accounts?: Contact_Result[] | null;
              }
              interface Account extends Account_Base, Account_Relationships {
                ownerid_bind$systemusers?: string | null;
                ownerid_bind$teams?: string | null;
                primarycontactid_bind$contacts?: string | null;
              }
              interface Account_Create extends Account {
              }
              interface Account_Update extends Account {
              }
              interface Account_Select {
                accountid: WebAttribute<Account_Select, { accountid: string | null }, {  }>;
                donotphone: WebAttribute<Account_Select, { donotphone: boolean | null }, {  }>;
                industrycode: WebAttribute<Account_Select, { industrycode: account_industrycode | null }, { industrycode_formatted?: string }>;
                name: WebAttribute<Account_Select, { name: string | null }, {  }>;
                openedon: WebAttribute<Account_Select, { openedon: Date | null }, { openedon_formatted?: string }>;
                ownerid_guid: WebAttribute<Account_Select, { ownerid_guid: string | null }, { ownerid_formatted?: string }>;
                primarycontactid_guid: WebAttribute<Account_Select, { primarycontactid_guid: string | null }, { primarycontactid_formatted?: string }>;
                rate: WebAttribute<Account_Select, { rate: number | null }, {  }>;
                revenue: WebAttribute<Account_Select, { revenue: number | null; transactioncurrencyid_guid: string | null }, { revenue_formatted?: string; transactioncurrencyid_formatted?: string }>;
              }
              interface Account_Filter {
                accountid: XQW.Guid;
                donotphone: boolean;
                industrycode: account_industrycode;
                name: string;
                openedon: Date;
                ownerid_guid: XQW.Guid;
                primarycontactid_guid: XQW.Guid;
                rate: any;
                revenue: number;
              }
              interface Account_Expand {
                contact_customer_accounts: WebExpand<Account_Expand, Contact_Select, Contact_Filter, { contact_customer_accounts: Contact_Result[] }>;
                ownerid: WebExpand<Account_Expand, SystemUser_Select & Team_Select, SystemUser_Filter & Team_Filter, { ownerid: SystemUser_Result } & { ownerid: Team_Result }>;
                primarycontactid: WebExpand<Account_Expand, Contact_Select, Contact_Filter, { primarycontactid: Contact_Result }>;
              }
              interface Account_FormattedResult {
                industrycode_formatted?: string;
                openedon_formatted?: string;
                ownerid_formatted?: string;
                primarycontactid_formatted?: string;
                revenue_formatted?: string;
                transactioncurrencyid_formatted?: string;
              }
              interface Account_Result extends Account_Base, Account_Relationships {
                "@odata.etag": string;
                ownerid_guid: string | null;
                primarycontactid_guid: string | null;
              }
              interface Account_RelatedOne {
                ownerid: WebMappingRetrieve<XDT.SystemUser_Select,XDT.SystemUser_Expand,XDT.SystemUser_Filter,XDT.SystemUser_Fixed,XDT.SystemUser_Result,XDT.SystemUser_FormattedResult> & WebMappingRetrieve<XDT.Team_Select,XDT.Team_Expand,XDT.Team_Filter,XDT.Team_Fixed,XDT.Team_Result,XDT.Team_FormattedResult>;
                primarycontactid: WebMappingRetrieve<XDT.Contact_Select,XDT.Contact_Expand,XDT.Contact_Filter,XDT.Contact_Fixed,XDT.Contact_Result,XDT.Contact_FormattedResult>;
              }
              interface Account_RelatedMany {
                contact_customer_accounts: WebMappingRetrieve<XDT.Contact_Select,XDT.Contact_Expand,XDT.Contact_Filter,XDT.Contact_Fixed,XDT.Contact_Result,XDT.Contact_FormattedResult>;
              }
            }
            interface WebEntitiesRetrieve {
              accounts: WebMappingRetrieve<XDT.Account_Select,XDT.Account_Expand,XDT.Account_Filter,XDT.Account_Fixed,XDT.Account_Result,XDT.Account_FormattedResult>;
            }
            interface WebEntitiesRelated {
              accounts: WebMappingRelated<XDT.Account_RelatedOne,XDT.Account_RelatedMany>;
            }
            interface WebEntitiesCUDA {
              accounts: WebMappingCUDA<XDT.Account_Create,XDT.Account_Update,XDT.Account_Select>;
            }

            """.ReplaceLineEndings("\n"),
            files["Web/account.d.ts"]);
    }

    [Fact]
    public void Relationships_to_other_tables_are_left_out_but_can_be_bound()
    {
        var account = Generate([Account])["Web/account.d.ts"];

        Assert.DoesNotContain("Contact_Result", account, StringComparison.Ordinal);
        Assert.Contains("primarycontactid_bind$contacts?: string | null;", account, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_namespace_makes_the_interfaces_global()
    {
        var files = Generate([Account], settings: new TypeScriptSettings { Output = "out", Namespace = string.Empty });

        Assert.StartsWith("interface Account_Base extends WebEntity {\n", files["Web/account.d.ts"], StringComparison.Ordinal);
        Assert.Contains("accounts: WebMappingCUDA<Account_Create,Account_Update,Account_Select>;", files["Web/account.d.ts"], StringComparison.Ordinal);
    }

    [Fact]
    public void Writes_a_main_form_as_XrmDefinitelyTyped_does()
    {
        const string xml = """
            <form><tabs><tab name="General Tab"><columns><column><sections>
              <section name="b"><rows><row>
                <cell><control id="name" classid="{4273EDBD-AC1D-40D3-9FB2-095C621B552D}" datafieldname="name" /></cell>
                <cell><control id="name" classid="{4273EDBD-AC1D-40D3-9FB2-095C621B552D}" datafieldname="name" /></cell>
                <cell><control id="industrycode" classid="{3EF39988-22BB-4F0B-BBBE-64B5A3748AEE}" datafieldname="industrycode" /></cell>
              </row></rows></section>
              <section name="a"><rows><row>
                <cell><control id="primarycontactid" classid="{270BD3DB-D9AF-4782-9025-509E298DEC0A}" datafieldname="primarycontactid" /></cell>
                <cell><control id="slider" uniqueid="{1}" classid="{F9A8A302-114E-466A-B582-6771B2AE0D92}" datafieldname="openedon" /></cell>
                <cell><control id="Contacts" classid="{E7A81278-8635-4D9E-8D4D-59480B391C5B}"><parameters><TargetEntityType>contact</TargetEntityType></parameters></control></cell>
                <cell><control id="card" classid="{5C5600E0-1D6E-4205-A272-BE80DA87FD42}"><parameters><QuickForms>&lt;QuickFormIds&gt;&lt;QuickFormId entityname="contact"&gt;10000000-0000-0000-0000-000000000002&lt;/QuickFormId&gt;&lt;/QuickFormIds&gt;</QuickForms></parameters></control></cell>
              </row></rows></section>
              <section><rows /></section>
            </sections></column></columns></tab></tabs></form>
            """;

        var files = Generate([Account, Contact], [new(MainForm, "account", 2, "Mein Formular 1", xml), new(QuickForm, "contact", 6, "Card", "<form />")]);

        Assert.Equal(
            """
            declare namespace Form.account.Main {
              namespace MeinFormular1 {
                namespace Tabs {
                  interface GeneralTab extends Xrm.SectionCollectionBase {
                    get(name: "a"): Xrm.PageSection;
                    get(name: "b"): Xrm.PageSection;
                    get(name: string): undefined;
                    get(): Xrm.PageSection[];
                    get(index: number): Xrm.PageSection;
                    get(chooser: (item: Xrm.PageSection, index: number) => boolean): Xrm.PageSection[];
                  }
                }
                interface Attributes extends Xrm.AttributeCollectionBase {
                  get(name: "industrycode"): Xrm.OptionSetAttribute<account_industrycode>;
                  get(name: "name"): Xrm.Attribute<string>;
                  get(name: "openedon"): Xrm.DateAttribute;
                  get(name: "primarycontactid"): Xrm.LookupAttribute<"contact">;
                  get(name: string): undefined;
                  get(): Xrm.Attribute<any>[];
                  get(index: number): Xrm.Attribute<any>;
                  get(chooser: (item: Xrm.Attribute<any>, index: number) => boolean): Xrm.Attribute<any>[];
                }
                interface Controls extends Xrm.ControlCollectionBase {
                  get(name: "Contacts"): Xrm.SubGridControl<"contact">;
                  get(name: "industrycode"): Xrm.OptionSetControl<account_industrycode>;
                  get(name: "name"): Xrm.StringControl;
                  get(name: "name1"): Xrm.StringControl;
                  get(name: "primarycontactid"): Xrm.LookupControl<"contact">;
                  get(name: "slider"): Xrm.DateControl;
                  get(name: string): undefined;
                  get(): Xrm.BaseControl[];
                  get(index: number): Xrm.BaseControl;
                  get(chooser: (item: Xrm.BaseControl, index: number) => boolean): Xrm.BaseControl[];
                }
                interface QuickViewForms extends Xrm.QuickViewFormCollectionBase {
                  get(name: "card"): Form.contact.Quick.Card;
                  get(name: string): undefined;
                  get(): Xrm.QuickViewFormBase[];
                  get(index: number): Xrm.QuickViewFormBase;
                  get(chooser: (item: Xrm.QuickViewFormBase, index: number) => boolean): Xrm.QuickViewFormBase[];
                }
                interface Tabs extends Xrm.TabCollectionBase {
                  get(name: "General Tab"): Xrm.PageTab<Tabs.GeneralTab>;
                  get(name: string): undefined;
                  get(): Xrm.PageTab<Xrm.Collection<Xrm.PageSection>>[];
                  get(index: number): Xrm.PageTab<Xrm.Collection<Xrm.PageSection>>;
                  get(chooser: (item: Xrm.PageTab<Xrm.Collection<Xrm.PageSection>>, index: number) => boolean): Xrm.PageTab<Xrm.Collection<Xrm.PageSection>>[];
                }
              }
              interface MeinFormular1 extends Xrm.PageBase<MeinFormular1.Attributes,MeinFormular1.Tabs,MeinFormular1.Controls,MeinFormular1.QuickViewForms> {
                getAttribute(attributeName: "industrycode"): Xrm.OptionSetAttribute<account_industrycode>;
                getAttribute(attributeName: "name"): Xrm.Attribute<string>;
                getAttribute(attributeName: "openedon"): Xrm.DateAttribute;
                getAttribute(attributeName: "primarycontactid"): Xrm.LookupAttribute<"contact">;
                getAttribute(attributeName: string): undefined;
                getAttribute(delegateFunction: Xrm.Collection.MatchingDelegate<Xrm.Attribute<any>>): Xrm.Attribute<any>[];
                getControl(controlName: "Contacts"): Xrm.SubGridControl<"contact">;
                getControl(controlName: "industrycode"): Xrm.OptionSetControl<account_industrycode>;
                getControl(controlName: "name"): Xrm.StringControl;
                getControl(controlName: "name1"): Xrm.StringControl;
                getControl(controlName: "primarycontactid"): Xrm.LookupControl<"contact">;
                getControl(controlName: "slider"): Xrm.DateControl;
                getControl(controlName: string): undefined;
                getControl(delegateFunction: Xrm.Collection.MatchingDelegate<Xrm.Control<any>>): Xrm.Control<any>[];
              }
            }

            """.ReplaceLineEndings("\n"),
            files["Form/account/Main/MeinFormular1.d.ts"]);
    }

    [Fact]
    public void A_quick_view_form_has_only_what_it_shows()
    {
        const string xml = """
            <form><control id="header_name" classid="{4273EDBD-AC1D-40D3-9FB2-095C621B552D}" datafieldname="name" />
              <control id="openedon" classid="{5B773807-9FB2-42DB-97C3-7A91EFF8ADFF}" datafieldname="openedon" /></form>
            """;

        var form = Generate([Account], [new(QuickForm, "account", 6, "Card", xml)])["Form/account/Quick/Card.d.ts"];

        Assert.Contains("interface Card extends Xrm.QuickViewForm<Card.Tabs,Card.Controls> {", form, StringComparison.Ordinal);
        Assert.Contains("getAttribute(attributeName: \"openedon\")", form, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\"", form, StringComparison.Ordinal);
        Assert.DoesNotContain("header_name", form, StringComparison.Ordinal);
    }

    [Fact]
    public void Addresses_and_process_flows_add_controls_that_can_be_missing()
    {
        const string xml = """<form><control id="address1_composite" classid="{4273EDBD-AC1D-40D3-9FB2-095C621B552D}" datafieldname="address1_composite" /></form>""";
        const string process = """
            { "steps": { "list": [ { "__class": "EntityStep:#x", "description": "account", "steps": { "list": [ { "__class": "StageStep:#x", "steps": { "list": [
              { "__class": "StepStep:#x", "steps": { "list": [
                { "__class": "ControlStep:#x", "controlId": "primarycontactid", "dataFieldName": "primarycontactid", "classId": "{270BD3DB-D9AF-4782-9025-509E298DEC0A}", "entity": { "entityName": "contact" } } ] } },
              { "__class": "StepStep:#x", "steps": { "list": [
                { "__class": "ControlStep:#x", "controlId": "primarycontactid", "dataFieldName": "primarycontactid", "classId": "{270BD3DB-D9AF-4782-9025-509E298DEC0A}" } ] } } ] } } ] } } ] } }
            """;

        var form = Generate([Account], [new(MainForm, "account", 2, "Main", xml)], [process])["Form/account/Main/Main.d.ts"];

        Assert.Contains("getAttribute(attributeName: \"address1_city\"): Xrm.Attribute<string> | null;", form, StringComparison.Ordinal);
        Assert.Contains("getControl(controlName: \"address1_composite_compositionLinkControl_address1_city\"): Xrm.StringControl | null;", form, StringComparison.Ordinal);
        Assert.Contains("getAttribute(attributeName: \"primarycontactid\"): Xrm.LookupAttribute<\"contact\"> | null;", form, StringComparison.Ordinal);
        Assert.Contains("getControl(controlName: \"header_process_primarycontactid\"): Xrm.LookupControl<\"contact\"> | null;", form, StringComparison.Ordinal);
        Assert.Contains("getControl(controlName: \"header_process_primarycontactid_1\"): Xrm.LookupControl<\"contact\"> | null;", form, StringComparison.Ordinal);
    }

    [Fact]
    public void Forms_with_the_same_name_are_numbered_by_their_id()
    {
        FormSource Form(Guid id, int type = 2) => new(id, "account", type, "Main", "<form />");

        var files = Generate([Account], [Form(QuickForm), Form(MainForm), Form(Guid.NewGuid(), type: 11)]);

        Assert.Equal(["Form/account/Main/Main.d.ts", "Form/account/Main/Main1.d.ts"], files.Keys.Where(k => k.StartsWith("Form/", StringComparison.Ordinal)));
        Assert.Contains("interface Main1 extends", files["Form/account/Main/Main1.d.ts"], StringComparison.Ordinal);
    }

    [Fact]
    public void Names_that_differ_only_in_case_share_a_file()
    {
        var files = Generate([Account], [new(MainForm, "account", 2, "Email", "<form />"), new(QuickForm, "account", 2, "EMail", "<form />")]);

        var content = files["Form/account/Main/Email.d.ts"];
        Assert.Contains("interface Email extends", content, StringComparison.Ordinal);
        Assert.Contains("interface EMail extends", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Writes_choices_languages_and_images()
    {
        var files = Generate([Account]);

        Assert.Equal("declare const enum account_industrycode {\n  Retail = 1,\n  Retail_2 = 2,\n}\n", files["_internal/Enum/account_industrycode.d.ts"]);
        Assert.Equal("declare const enum LCID {\n  German = 1031,\n  Language_9999 = 9999,\n}\n", files["_internal/Enum/LCID.d.ts"]);
        Assert.Equal("type WebResourceImage = \"cts_/a.png\"\n  | \"cts_/b.png\"\n", files["_internal/WebResources.d.ts"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_types_of_the_client_API_come_along_unless_a_project_has_them(bool staticTypes)
    {
        var files = Generate([Account], settings: new TypeScriptSettings { Output = "out", StaticTypes = staticTypes });

        Assert.Equal(staticTypes, files.ContainsKey("xrm.d.ts"));
        Assert.Equal(staticTypes, files.ContainsKey("dg.xrmquery.web.d.ts"));
    }

    [Theory]
    [InlineData("Mein Formular (neu)", "MeinFormularneu")]
    [InlineData("1. Größe", "_1Größe")]
    [InlineData("class", "_class")]
    [InlineData("–", "_EmptyString")]
    [InlineData(null, "_EmptyString")]
    public void Identifiers_leave_out_what_TypeScript_does_not_allow(string? text, string expected) => Assert.Equal(expected, TypeScriptText.Identifier(text));

    private static TableModel Empty(string name, string schemaName) => new(name, schemaName, $"{name}s", $"{name}id", true, [], [], []);

    private static IReadOnlyDictionary<string, string> Generate(
        IReadOnlyList<TableModel> tables,
        IReadOnlyList<FormSource>? forms = null,
        IReadOnlyList<string>? processes = null,
        TypeScriptSettings? settings = null) => TypeScriptGenerator.Generate(
            new EnvironmentModel(tables, forms ?? [], processes ?? [], ["cts_/a.png", "cts_/b.png"], [1031, 9999]),
            settings ?? new TypeScriptSettings { Output = "out" });
}
