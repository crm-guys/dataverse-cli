using System;
using System.Collections.Generic;
using Microsoft.Xrm.Sdk;

namespace DaxifPlugins
{
    using ExtendedConfig = Tuple<string, string, string, bool, bool, string, string>;
    using MainConfig = Tuple<string, bool, int, int, int, string>;
    using RequestParameterConfig = Tuple<string, string, string, bool, bool, string, int>;
    using ResponsePropertyConfig = Tuple<string, string, string, bool, string, int>;

    /// <summary>A base class that declares a custom API in Daxif's format.</summary>
    public abstract class CustomAPI : IPlugin
    {
        public Tuple<MainConfig, ExtendedConfig, IEnumerable<RequestParameterConfig>, IEnumerable<ResponsePropertyConfig>> GetCustomAPIConfig() =>
            Tuple.Create(
                Tuple.Create(GetType().Name, false, 0, 0, 0, (string)null),
                Tuple.Create(GetType().FullName, (string)null, (string)null, false, false, (string)null, "description"),
                (IEnumerable<RequestParameterConfig>)new[] { Tuple.Create("Amount", "Amount", "Amount", false, true, (string)null, 7) },
                (IEnumerable<ResponsePropertyConfig>)new[] { Tuple.Create("Result", "Result", "Result", false, (string)null, 10) });

        public void Execute(IServiceProvider serviceProvider)
        {
        }
    }
}
