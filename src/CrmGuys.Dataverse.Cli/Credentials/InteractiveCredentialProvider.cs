using Azure.Core;
using Azure.Identity;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Cli.Credentials;

/// <summary>
/// Signs in through the system browser with the client ID of Microsoft's Dataverse SDK sample.
/// Tokens are cached only in Azure.Identity's encrypted persistent cache. Per profile, the
/// <c>accounts</c> directory of the dv home keeps the authentication record: which account
/// signed in, never a token. Without it, every run would open the browser again.
/// </summary>
internal sealed class InteractiveCredentialProvider : ICredentialProvider
{
    /// <summary>The client ID that Microsoft's Dataverse SDK uses as its sample.</summary>
    internal const string SdkSampleClientId = "51f81489-12ee-4a9e-aaae-a2591f45987d";

    /// <summary>The name of the persistent token cache.</summary>
    internal const string TokenCacheName = "dv";

    private readonly string _accountsDirectory;

    /// <summary>Creates the provider.</summary>
    /// <param name="home">The dv home that keeps the authentication records.</param>
    public InteractiveCredentialProvider(DvHome home) => _accountsDirectory = Path.Combine(home.Path, "accounts");

    /// <inheritdoc/>
    public async Task<TokenCredential> GetCredentialAsync(Profile profile, Action<string> notice, CancellationToken cancellationToken)
    {
        var path = RecordPath(profile.Name);
        var record = await ReadRecordAsync(path, cancellationToken).ConfigureAwait(false);
        var credential = new InteractiveBrowserCredential(new InteractiveBrowserCredentialOptions
        {
            // without it, Azure.Identity falls back to the client ID of the Azure CLI
            ClientId = SdkSampleClientId,
            TokenCachePersistenceOptions = new TokenCachePersistenceOptions { Name = TokenCacheName },
            AuthenticationRecord = record,
        });

        if (record is null)
        {
            notice($"Signing in to {profile.Environment} in the browser...");
            record = await credential.AuthenticateAsync(
                new TokenRequestContext([profile.Environment.DefaultScope]),
                cancellationToken).ConfigureAwait(false);
            await WriteRecordAsync(path, record, cancellationToken).ConfigureAwait(false);
        }

        return credential;
    }

    /// <inheritdoc/>
    public void Forget(string profileName)
    {
        var path = RecordPath(profileName);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static async Task<AuthenticationRecord?> ReadRecordAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            return await AuthenticationRecord.DeserializeAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteRecordAsync(string path, AuthenticationRecord record, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stream = File.Create(path);
        await using (stream.ConfigureAwait(false))
        {
            await record.SerializeAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    // profile names compare without case; one file per name on every file system
    private string RecordPath(string profileName)
    {
        ProfileName.Validate(profileName);
        return Path.Combine(_accountsDirectory, profileName.ToLowerInvariant() + ".json");
    }
}
