using System;
using System.Collections.Generic;

namespace CrmGuys.Dataverse.Plugins;

/// <summary>The settings of a step, whatever class its table has.</summary>
internal interface IPluginStepConfig
{
    string Message { get; }

    string LogicalName { get; }

    ExecutionStage ExecutionStage { get; }

    ExecutionMode ExecutionMode { get; }

    Deployment Deployment { get; }

    int ExecutionOrder { get; }

    string? Name { get; }

    string? FilteredAttributes { get; }

    Guid UserContext { get; }

    IEnumerable<ImageConfig> Images { get; }
}
