namespace CrmGuys.Dataverse.Core.Publishers;

/// <summary>A publisher in a Dataverse environment.</summary>
/// <param name="Id">The publisher ID.</param>
/// <param name="UniqueName">The unique name.</param>
/// <param name="DisplayName">The display name (Dataverse calls it friendly name).</param>
/// <param name="Prefix">The customization prefix of schema names.</param>
/// <param name="OptionValuePrefix">The prefix of choice option values, from 10000 to 99999.</param>
/// <param name="Description">The description, if any.</param>
public sealed record Publisher(Guid Id, string UniqueName, string DisplayName, string Prefix, int OptionValuePrefix, string? Description);

/// <summary>The values of a publisher to create.</summary>
/// <param name="UniqueName">The unique name; see <see cref="PublisherService.CreateAsync"/> for the rules.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="Prefix">The customization prefix.</param>
/// <param name="OptionValuePrefix">The prefix of choice option values; derived from <paramref name="Prefix"/> when <see langword="null"/>.</param>
/// <param name="Description">The description, if any.</param>
public sealed record NewPublisher(string UniqueName, string DisplayName, string Prefix, int? OptionValuePrefix = null, string? Description = null);
