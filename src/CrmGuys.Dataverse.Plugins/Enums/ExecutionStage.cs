namespace CrmGuys.Dataverse.Plugins;

/// <summary>The stage of the event pipeline a step runs in.</summary>
public enum ExecutionStage
{
    /// <summary>Before the main operation, usually outside its transaction.</summary>
    PreValidation = 10,

    /// <summary>Before the main operation, inside its transaction.</summary>
    PreOperation = 20,

    /// <summary>After the main operation, inside its transaction when synchronous.</summary>
    PostOperation = 40,
}
