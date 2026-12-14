using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Publishers;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Solutions;

namespace CrmGuys.Dataverse.Core.Tests.Support;

/// <summary>A solution of the Contoso publisher (prefix cts, option value prefix 12345) in an environment with English and German.</summary>
public static class SchemaFixtures
{
    public static readonly Guid SolutionId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static readonly Publisher Publisher = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), "contoso", "Contoso", "cts", 12345, null);

    public static readonly Solution Solution = new(SolutionId, "contoso_core", "Contoso Core", "1.0.0.0", false, null, Publisher);

    public static SchemaContext Context(int? defaultLanguage = null) => new(Solution, new LabelLanguages(1033, [1033, 1031], defaultLanguage));
}
