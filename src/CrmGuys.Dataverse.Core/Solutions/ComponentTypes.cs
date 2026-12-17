namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>Where dv reads the name of a component from.</summary>
internal enum NameSource
{
    /// <summary>Nowhere: the type has no name dv can read.</summary>
    None,

    /// <summary>The table definition.</summary>
    Table,

    /// <summary>The column definition, through the column's table.</summary>
    Column,

    /// <summary>The global choice definition.</summary>
    Choice,

    /// <summary>The relationship definition.</summary>
    Relationship,

    /// <summary>The key definition, through the key's table.</summary>
    Key,

    /// <summary>A record of the type's table.</summary>
    Record,
}

/// <summary>A component type and where the names of its components are.</summary>
/// <param name="Number">The component type number.</param>
/// <param name="Name">The name dv gives the type.</param>
/// <param name="Source">Where the names of its components are.</param>
/// <param name="Table">The logical name of the table holding its components, for <see cref="NameSource.Record"/>.</param>
internal sealed record ComponentType(int Number, string Name, NameSource Source, string? Table = null);

/// <summary>
/// The component types with the same number in every environment. The others are defined per
/// environment in <c>solutioncomponentdefinition</c> and named after their table.
/// </summary>
internal static class ComponentTypes
{
    /// <summary>Gets the types by number.</summary>
    internal static IReadOnlyDictionary<int, ComponentType> Fixed { get; } = new ComponentType[]
    {
        new(1, "table", NameSource.Table),
        new(2, "column", NameSource.Column),
        new(9, "choice", NameSource.Choice),
        new(10, "relationship", NameSource.Relationship),
        new(14, "key", NameSource.Key),
        Record(16, "privilege", "privilege"),
        Record(20, "role", "role"),
        new(21, "rolePrivilege", NameSource.None),
        Record(22, "displayString", "displaystring"),
        Record(25, "organization", "organization"),
        Record(26, "view", "savedquery"),
        Record(29, "process", "workflow"),
        Record(31, "report", "report"),
        Record(36, "emailTemplate", "template"),
        Record(37, "contractTemplate", "contracttemplate"),
        Record(38, "articleTemplate", "kbarticletemplate"),
        Record(39, "mailMergeTemplate", "mailmergetemplate"),
        Record(44, "duplicateRule", "duplicaterule"),
        Record(45, "duplicateRuleCondition", "duplicaterulecondition"),
        Record(46, "tableMap", "entitymap"),
        Record(47, "columnMap", "attributemap"),
        new(48, "ribbonCommand", NameSource.None),
        new(49, "ribbonContextGroup", NameSource.None),
        new(50, "ribbonCustomization", NameSource.None),
        new(52, "ribbonRule", NameSource.None),
        new(53, "ribbonTabToCommandMap", NameSource.None),
        new(55, "ribbonDiff", NameSource.None),
        Record(59, "chart", "savedqueryvisualization"),
        Record(60, "form", "systemform"),
        Record(61, "webResource", "webresource"),
        Record(62, "siteMap", "sitemap"),
        Record(63, "connectionRole", "connectionrole"),
        Record(64, "complexControl", "complexcontrol"),
        Record(65, "hierarchyRule", "hierarchyrule"),
        Record(66, "customControl", "customcontrol"),
        Record(68, "customControlDefaultConfig", "customcontroldefaultconfig"),
        Record(70, "fieldSecurityProfile", "fieldsecurityprofile"),
        Record(71, "fieldPermission", "fieldpermission"),
        Record(80, "modelDrivenApp", "appmodule"),
        Record(90, "pluginType", "plugintype"),
        Record(91, "pluginAssembly", "pluginassembly"),
        Record(92, "pluginStep", "sdkmessageprocessingstep"),
        Record(93, "pluginStepImage", "sdkmessageprocessingstepimage"),
        Record(95, "serviceEndpoint", "serviceendpoint"),
        Record(150, "routingRule", "routingrule"),
        Record(151, "routingRuleItem", "routingruleitem"),
        Record(152, "sla", "sla"),
        Record(153, "slaItem", "slaitem"),
        Record(154, "convertRule", "convertrule"),
        Record(155, "convertRuleItem", "convertruleitem"),
        Record(161, "mobileOfflineProfile", "mobileofflineprofile"),
        Record(162, "mobileOfflineProfileItem", "mobileofflineprofileitem"),
        Record(165, "similarityRule", "similarityrule"),
        Record(208, "importMap", "importmap"),
        Record(300, "canvasApp", "canvasapp"),
        Record(371, "connector", "connector"),
        Record(372, "connector", "connector"),
        Record(430, "tableAnalyticsConfig", "entityanalyticsconfig"),
        Record(431, "columnImageConfig", "attributeimageconfig"),
        Record(432, "tableImageConfig", "entityimageconfig"),
    }.ToDictionary(type => type.Number);

    /// <summary>Gets the type of a component that is a record of a table defined per environment.</summary>
    /// <param name="number">The component type number.</param>
    /// <param name="table">The logical name of the table, which is also the name of the type.</param>
    /// <returns>The type.</returns>
    internal static ComponentType Defined(int number, string table) => Record(number, table, table);

    private static ComponentType Record(int number, string name, string table) => new(number, name, NameSource.Record, table);
}
