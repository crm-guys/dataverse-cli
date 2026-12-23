using Microsoft.Xrm.Sdk;

namespace CrmGuys.Dataverse.Plugins.Tests;

public sealed class PluginTests
{
    [Theory]
    [InlineData("Update", "account", 40, 0, "update")]
    [InlineData("Update", "account", 40, 1, "update async")]
    [InlineData("Update", "contact", 40, 0, null)]
    [InlineData("Update", "account", 20, 0, null)]
    [InlineData("Associate", "contact", 40, 0, "associate")]
    [InlineData("cts_Approve", "account", 40, 0, "approve")]
    public void Runs_the_handler_of_the_matching_step(string message, string table, int stage, int mode, string? expected)
    {
        var calls = new List<string>();
        var plugin = new TestPlugin((name, _) => calls.Add(name));

        plugin.Execute(new FakeServices().With("MessageName", message).With("PrimaryEntityName", table).With("Stage", stage).With("Mode", mode));

        Assert.Equal(expected is null ? [] : [expected], calls);
    }

    [Fact]
    public void Runs_an_asynchronous_step_when_the_context_leaves_the_mode_out()
    {
        var calls = 0;
        var plugin = new AsyncPlugin(() => calls++);

        plugin.Execute(new FakeServices());

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Gives_the_handler_a_service_for_each_user()
    {
        var services = new FakeServices();

        new TestPlugin((_, _) => { }).Execute(services);

        Assert.Equal([services.Execution.UserId, services.Execution.InitiatingUserId, null], services.Users);
    }

    [Fact]
    public void Traces_text_with_braces_as_it_is()
    {
        var services = new FakeServices();

        new TestPlugin((_, context) =>
        {
            context.Trace("{\"id\": 1}");
            context.Trace("{0} of {1}", 1, 2);
        }).Execute(services);

        Assert.Contains(services.Log, l => l.EndsWith("| {\"id\": 1}", StringComparison.Ordinal));
        Assert.Contains(services.Log, l => l.EndsWith("| 1 of 2", StringComparison.Ordinal));
    }

    [Fact]
    public void Finds_images_by_name()
    {
        var images = new EntityImageCollection { ["PreImage"] = new Entity("account") { ["name"] = "Contoso" } };
        var found = new List<Entity?>();

        new TestPlugin((_, context) =>
        {
            found.Add(TestPlugin.Before(context));
            found.Add(TestPlugin.After(context));
        }).Execute(new FakeServices().With("PreEntityImages", images));

        Assert.Equal("Contoso", found[0]!["name"]);
        Assert.Null(found[1]);
    }

    [Fact]
    public void Calls_the_overridden_methods_around_the_handler()
    {
        var plugin = new ExtendedPlugin(fail: false);

        plugin.Execute(new FakeServices());

        Assert.Equal(["executing", "handler with own service", "executed"], plugin.Calls);
    }

    [Fact]
    public void Throws_the_original_exception_after_OnException()
    {
        var plugin = new ExtendedPlugin(fail: true);

        var exception = Assert.Throws<InvalidPluginExecutionException>(() => plugin.Execute(new FakeServices()));

        Assert.Equal("failed", exception.Message);
        Assert.Equal(["executing", "exception failed"], plugin.Calls);
    }

    [Fact]
    public void Refuses_an_expression_that_is_no_column()
    {
        var exception = Assert.Throws<ArgumentException>(() => new WrongColumnPlugin());

        Assert.Contains("is not a column", exception.Message, StringComparison.Ordinal);
    }

    private sealed class Account() : Entity("account");

    private sealed class TestPlugin : Plugin
    {
        public TestPlugin(Action<string, LocalPluginContext> handler)
        {
            RegisterPluginStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, c => handler("update", c));
            RegisterPluginStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, c => handler("update async", c))
                .SetExecutionMode(ExecutionMode.Asynchronous);
            RegisterPluginStep(EventOperation.Associate, ExecutionStage.PostOperation, c => handler("associate", c));
            RegisterPluginStep("cts_Approve", ExecutionStage.PostOperation, c => handler("approve", c), "account");
        }

        public static Entity? Before(LocalPluginContext context) => GetPreImage<Entity>(context);

        public static Entity? After(LocalPluginContext context) => GetPostImage<Entity>(context);
    }

    private sealed class AsyncPlugin : Plugin
    {
        public AsyncPlugin(Action handler) =>
            RegisterPluginStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, _ => handler())
                .SetExecutionMode(ExecutionMode.Asynchronous);
    }

    private sealed class WrongColumnPlugin : Plugin
    {
        public WrongColumnPlugin() =>
            RegisterPluginStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, _ => { })
                .AddFilteredAttributes(x => x.ToString());
    }

    private sealed class ExtendedContext(IServiceProvider services) : LocalPluginContext(services)
    {
        public string OwnService { get; } = "own service";
    }

    private sealed class ExtendedPlugin : Plugin
    {
        public ExtendedPlugin(bool fail) =>
            RegisterPluginStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, context =>
            {
                if (fail)
                {
                    throw new InvalidPluginExecutionException("failed");
                }

                Calls.Add("handler with " + ((ExtendedContext)context).OwnService);
            });

        public List<string> Calls { get; } = [];

        protected override LocalPluginContext CreateContext(IServiceProvider serviceProvider) => new ExtendedContext(serviceProvider);

        protected override void OnExecuting(LocalPluginContext context) => Calls.Add("executing");

        protected override void OnExecuted(LocalPluginContext context) => Calls.Add("executed");

        protected override void OnException(LocalPluginContext context, Exception exception) => Calls.Add("exception " + exception.Message);
    }
}
