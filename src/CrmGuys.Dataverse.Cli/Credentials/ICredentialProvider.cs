using Azure.Core;
using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Cli.Credentials;

/// <summary>Supplies the credential that commands use to call Dataverse for a profile.</summary>
internal interface ICredentialProvider
{
    /// <summary>Gets a credential for the profile's environment, signing in first when needed.</summary>
    /// <param name="profile">The profile whose environment the credential is for.</param>
    /// <param name="notice">Writes a message for people, for example before a browser opens.</param>
    /// <param name="cancellationToken">Cancels signing in.</param>
    /// <returns>The credential.</returns>
    Task<TokenCredential> GetCredentialAsync(Profile profile, Action<string> notice, CancellationToken cancellationToken);

    /// <summary>Forgets what was stored about the sign-in of a profile, for example when it is deleted.</summary>
    /// <param name="profileName">The profile name.</param>
    void Forget(string profileName);
}
