using System;
using CrmGuys.Dataverse.Plugins;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Client;

namespace PackagePlugins
{
    [EntityLogicalName("account")]
    public class Account : Entity
    {
        public Account()
            : base("account")
        {
        }

        [AttributeLogicalName("name")]
        public string Name => GetAttributeValue<string>("name");

        public int? NumberOfEmployees => GetAttributeValue<int?>("numberofemployees");

        [AttributeLogicalName("accountid")]
        public Guid AccountKey => Id;
    }

    public class AccountPlugin : Plugin
    {
        public AccountPlugin()
            : base(typeof(AccountPlugin))
        {
            RegisterPluginStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, Handle)
                .SetDeployment(Deployment.ServerOnly)
                .SetExecutionMode(ExecutionMode.Asynchronous)
                .SetExecutionOrder(3)
                .SetUserContext(new Guid("11111111-1111-1111-1111-111111111111"))
                .AddFilteredAttributes(x => x.Name, x => x.NumberOfEmployees, x => x.AccountKey)
                .AddFilteredAttributes("Fax")
                .AddImage(ImageType.PreImage, x => x.Name)
                .AddImage("After", "AfterAlias", ImageType.PostImage, "fax", "name")
                .AddImage(ImageType.Both);
        }

        private void Handle(LocalPluginContext context)
        {
        }
    }

    public class MessagePlugin : Plugin
    {
        public MessagePlugin()
        {
            RegisterPluginStep(EventOperation.Associate, ExecutionStage.PostOperation, Handle);
            RegisterPluginStep(EventOperation.Create, ExecutionStage.PreOperation, Handle, "contact");
            RegisterPluginStep<Account>("cts_Approve", ExecutionStage.PreValidation, Handle);
        }

        private void Handle(LocalPluginContext context)
        {
        }
    }

    public class SumApi : CustomAPI
    {
        public SumApi()
        {
            RegisterCustomAPI("cts_sum", Handle)
                .Bind<Account>(BindingType.Entity)
                .MakeFunction()
                .MakePrivate()
                .EnableForWorkFlow()
                .EnableCustomization()
                .AllowCustomProcessingStep(AllowedCustomProcessingStepType.AsyncOnly)
                .SetDescription("Adds numbers")
                .WithExecutePrivilegeName("prvReadAccount")
                .AddRequestParameter("Amount", CustomApiParameterType.Integer, isOptional: true)
                .AddRequestParameter("Target2", CustomApiParameterType.EntityReference, "Second", logicalEntityName: "account")
                .AddResponseProperty("Result", CustomApiParameterType.String);
        }

        private void Handle(LocalPluginContext context)
        {
        }
    }
}
