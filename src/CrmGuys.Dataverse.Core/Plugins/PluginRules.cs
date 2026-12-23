namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>Finds registrations that Dataverse rejects or runs differently than declared.</summary>
internal static class PluginRules
{
    // the property of the message that holds the record an image is taken of
    private static readonly Dictionary<string, string> ImageProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Assign"] = "Target",
        ["Create"] = "Id",
        ["CreateMultiple"] = "Ids",
        ["Delete"] = "Target",
        ["DeliverIncoming"] = "EmailId",
        ["DeliverPromote"] = "EmailId",
        ["Merge"] = "Target",
        ["Route"] = "Target",
        ["Send"] = "EmailId",
        ["SetState"] = "EntityMoniker",
        ["SetStateDynamicEntity"] = "EntityMoniker",
        ["Update"] = "Target",
        ["UpdateMultiple"] = "Targets",
    };

    /// <summary>Gets what an image's <c>messagepropertyname</c> must be.</summary>
    /// <param name="message">The message of the step.</param>
    /// <returns>The property name.</returns>
    /// <exception cref="InputException">The message supports no images.</exception>
    internal static string ImageProperty(string message) =>
        ImageProperties.TryGetValue(message, out var property) ? property : throw new InputException($"Message '{message}' supports no images.");

    /// <summary>Checks all registrations of an assembly.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <exception cref="InputException">At least one registration is invalid; the message lists all of them.</exception>
    internal static void Validate(PluginAssembly assembly)
    {
        var steps = assembly.Types.SelectMany(t => t.Steps).ToList();
        var errors = steps.SelectMany(s => Errors(s).Select(e => $"{s.Name}: {e}")).ToList();
        errors.AddRange(steps.GroupBy(StepKey.Of).Where(g => g.Count() > 1).Select(g => $"{g.First().Name}: declared {g.Count()} times."));
        errors.AddRange(assembly.Types.Where(t => t.CustomApi is not null)
            .GroupBy(t => t.CustomApi!.UniqueName, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => $"Custom API '{g.Key}' is declared by {string.Join(" and ", g.Select(t => t.Name))}."));
        if (errors.Count > 0)
        {
            throw new InputException($"The assembly has invalid plugin registrations:\n  {string.Join("\n  ", errors)}");
        }
    }

    private static IEnumerable<string> Errors(PluginStep step)
    {
        if (step.Stage is not (PluginStep.PreValidation or PluginStep.PreOperation or PluginStep.PostOperation))
        {
            yield return $"stage {step.Stage} does not exist; use 10, 20 or 40.";
        }

        if (step.IsAsync && step.Stage != PluginStep.PostOperation)
        {
            yield return "only a post-operation step can be asynchronous.";
        }

        if (IsMessage("Associate") || IsMessage("Disassociate"))
        {
            if (step.Table is not null)
            {
                yield return $"{step.Message} cannot be limited to a table.";
            }

            if (step.FilterColumns.Count > 0)
            {
                yield return $"{step.Message} cannot filter by columns.";
            }
        }

        if (step.Images.Count == 0)
        {
            yield break;
        }

        if (!ImageProperties.ContainsKey(step.Message))
        {
            yield return $"message '{step.Message}' supports no images.";
        }

        if (step.Images.GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            yield return $"image '{twice.Key}' is declared more than once.";
        }

        if (IsMessage("Create") && step.Images.Any(i => i.Kind != 1))
        {
            yield return "a created record has no pre-image.";
        }

        if (IsMessage("Delete") && step.Images.Any(i => i.Kind != 0))
        {
            yield return "a deleted record has no post-image.";
        }
        else if (step.Stage != PluginStep.PostOperation && step.Images.Any(i => i.Kind != 0))
        {
            yield return "a post-image exists only in the post-operation stage.";
        }

        bool IsMessage(string name) => step.Message.Equals(name, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>What identifies a step: a class has at most one step per key.</summary>
/// <param name="TypeName">The full name of the class.</param>
/// <param name="Message">The message in lower case.</param>
/// <param name="Table">The table, empty for every table.</param>
/// <param name="Stage">The stage.</param>
/// <param name="IsAsync">Whether the step is asynchronous.</param>
internal readonly record struct StepKey(string TypeName, string Message, string Table, int Stage, bool IsAsync)
{
    /// <summary>Gets the key of a step.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The key.</returns>
    internal static StepKey Of(PluginStep step) =>
        new(step.TypeName, step.Message.ToLowerInvariant(), step.Table?.ToLowerInvariant() ?? string.Empty, step.Stage, step.IsAsync);
}
