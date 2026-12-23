using System;
using Microsoft.Xrm.Sdk;

namespace DaxifPlugins
{
    public class AccountPlugin : Plugin
    {
        public AccountPlugin()
        {
            Register("Update", "account", 40, filter: "name,fax", images: Tuple.Create("Before", "Before", 0, "name"));
            Register("Create", "account", 20, rank: 5);
            Register("Delete", "account", 40, mode: 1);
        }
    }

    public class AnyTablePlugin : Plugin
    {
        public AnyTablePlugin() => Register("Associate", null, 40);
    }

#if EXTRA
    public class ContactPlugin : Plugin
    {
        public ContactPlugin() => Register("Update", "contact", 20, filter: "fax");
    }
#endif

    /// <summary>Declares nothing: its steps are registered by hand.</summary>
    public class ManualPlugin : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
        }
    }

    public class dvtest_sum : CustomAPI
    {
    }
}
