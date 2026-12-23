namespace CrmGuys.Dataverse.Plugins.Tests;

public sealed class CustomAPITests
{
    [Fact]
    public void Runs_the_handler()
    {
        var services = new FakeServices().With("MessageName", "cts_double").With("PrimaryEntityName", "none").With("Stage", 30);
        services.Execution.InputParameters["Amount"] = 21;

        new DoubleApi().Execute(services);

        Assert.Equal(42, services.Execution.OutputParameters["Result"]);
    }

    [Fact]
    public void A_class_registers_exactly_one_custom_api()
    {
        Assert.Throws<InvalidOperationException>(() => new EmptyApi().GetCustomAPIConfig());
        Assert.Throws<InvalidOperationException>(() => new TwoApis());
    }

    private sealed class DoubleApi : CustomAPI
    {
        public DoubleApi() =>
            RegisterCustomAPI("cts_double", context =>
            {
                var execution = context.PluginExecutionContext;
                execution.OutputParameters["Result"] = 2 * (int)execution.InputParameters["Amount"];
            });
    }

    private sealed class EmptyApi : CustomAPI;

    private sealed class TwoApis : CustomAPI
    {
        public TwoApis()
        {
            RegisterCustomAPI("cts_one", _ => { });
            RegisterCustomAPI("cts_two", _ => { });
        }
    }
}
