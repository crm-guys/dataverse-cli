using Azure.Core;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>What a <see cref="DataverseClient"/> connects with.</summary>
/// <param name="Environment">The environment to send requests to.</param>
/// <param name="Credential">Supplies access tokens for the environment; the caller creates it.</param>
/// <param name="AffinityScope">
/// The name under which server affinity is kept across runs: the profile name, or
/// <see cref="AffinityStore.EnvironmentScope"/> for a run without a profile, or <see langword="null"/>
/// to keep none.
/// </param>
public sealed record DataverseConnection(EnvironmentUrl Environment, TokenCredential Credential, string? AffinityScope);
