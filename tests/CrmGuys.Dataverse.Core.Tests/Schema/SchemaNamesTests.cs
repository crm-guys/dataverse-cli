using CrmGuys.Dataverse.Core.Schema;

namespace CrmGuys.Dataverse.Core.Tests.Schema;

public sealed class SchemaNamesTests
{
    [Theory]
    [InlineData("cts_project")]
    [InlineData("cts_project_2")]
    [InlineData("cts_1st")]
    public void Lower_case_names_with_the_prefix_are_valid(string name) => SchemaNames.Validate(name, "cts", "table");

    [Theory]
    [InlineData("cts_Project", "lower case")]
    [InlineData("fab_project", "must start with 'cts_'")]
    [InlineData("ctsproject", "must start with 'cts_'")]
    [InlineData("cts_", "only lower-case letters")]
    [InlineData("cts__x", "only lower-case letters")]
    [InlineData("cts_pro-ject", "only lower-case letters")]
    [InlineData("", "needs a schema name")]
    public void Other_names_are_refused_with_the_reason(string name, string reason)
    {
        var ex = Assert.Throws<InputException>(() => SchemaNames.Validate(name, "cts", "table"));

        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
    }
}
