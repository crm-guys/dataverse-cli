using CrmGuys.Dataverse.Cli.Credentials;
using CrmGuys.Dataverse.Core;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class InteractiveCredentialProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dv-cli-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Forget_deletes_the_account_record_of_the_profile_regardless_of_case()
    {
        var accounts = Directory.CreateDirectory(Path.Combine(_root, "accounts")).FullName;
        File.WriteAllText(Path.Combine(accounts, "dev.json"), "{}");
        File.WriteAllText(Path.Combine(accounts, "test.json"), "{}");

        new InteractiveCredentialProvider(new DvHome(_root)).Forget("Dev");

        Assert.Equal(["test.json"], Directory.GetFiles(accounts).Select(Path.GetFileName));
    }

    [Fact]
    public void Forget_without_any_record_does_nothing()
    {
        new InteractiveCredentialProvider(new DvHome(_root)).Forget("dev");

        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void The_client_id_is_the_sdk_sample()
    {
        Assert.Equal("51f81489-12ee-4a9e-aaae-a2591f45987d", InteractiveCredentialProvider.SdkSampleClientId);
    }
}
