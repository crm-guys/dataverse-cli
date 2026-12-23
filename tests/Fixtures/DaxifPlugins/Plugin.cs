using System;
using System.Collections.Generic;
using Microsoft.Xrm.Sdk;

namespace DaxifPlugins
{
    using ExtendedStepConfig = Tuple<int, int, string, int, string, string>;
    using ImageTuple = Tuple<string, string, int, string>;
    using StepConfig = Tuple<string, int, string, string>;

    /// <summary>A base class that declares steps in Daxif's format.</summary>
    public abstract class Plugin : IPlugin
    {
        private readonly List<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageTuple>>> _steps =
            new List<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageTuple>>>();

        public IEnumerable<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageTuple>>> PluginProcessingStepConfigs() => _steps;

        public virtual void Execute(IServiceProvider serviceProvider)
        {
        }

        protected void Register(string message, string table, int stage, int mode = 0, int rank = 1, string filter = null, params ImageTuple[] images) =>
            _steps.Add(Tuple.Create(
                Tuple.Create(GetType().FullName, stage, message, table),
                Tuple.Create(0, mode, (string)null, rank, filter, Guid.Empty.ToString()),
                (IEnumerable<ImageTuple>)images));
    }
}
