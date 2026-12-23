using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Client;
using XrmPluginCore;
using XrmPluginCore.Enums;

namespace CorePlugins
{
    [EntityLogicalName("account")]
    public class Account : Entity
    {
        public Account()
            : base("account")
        {
        }
    }

    public class AccountPlugin : Plugin
    {
        public AccountPlugin()
        {
            RegisterStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, Handle)
                .AddFilteredAttributes("name", "fax")
                .SetExecutionOrder(3)
                .SetExecutionMode(ExecutionMode.Asynchronous)
                .SetAsyncAutoDelete(true)
                .AddImage("Before", "Before", ImageType.PreImage, "name");
        }

        private void Handle(IExtendedServiceProvider provider)
        {
        }
    }

    public class SumApi : Plugin
    {
        public SumApi()
        {
            RegisterAPI("sum", Handle)
                .AddRequestParameter("Amount", CustomApiParameterType.Integer, isOptional: true)
                .AddResponseProperty("Result", CustomApiParameterType.String);
        }

        private void Handle(IExtendedServiceProvider provider)
        {
        }
    }
}
