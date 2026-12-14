using CrmGuys.Dataverse.Core.Authentication;

namespace CrmGuys.Dataverse.Core.Tests.Authentication;

public sealed class ClientIdsTests
{
    private const string OwnApp = "44444444-4444-4444-4444-444444444444";

    [Theory]
    [InlineData("sdk-sample")]
    [InlineData(" SDK-Sample ")]
    [InlineData("51f81489-12ee-4a9e-aaae-a2591f45987d")]
    public void Interactive_sign_in_accepts_the_sdk_sample_by_alias_or_id(string value)
    {
        Assert.Equal(new Guid("51f81489-12ee-4a9e-aaae-a2591f45987d"), ClientIds.ParseForInteractive(value));
    }

    [Fact]
    public void Interactive_sign_in_accepts_any_app_registration()
    {
        Assert.Equal(new Guid(OwnApp), ClientIds.ParseForInteractive(OwnApp));
    }

    [Theory]
    [InlineData("")]
    [InlineData("azure-cli")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Anything_else_is_not_a_client_id(string value)
    {
        var ex = Assert.Throws<InputException>(() => ClientIds.ParseForInteractive(value));

        Assert.Contains("sdk-sample", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sdk-sample")]
    [InlineData("51F81489-12EE-4A9E-AAAE-A2591F45987D")]
    public void Client_secret_sign_in_refuses_the_sdk_sample_by_alias_and_by_id(string value)
    {
        var ex = Assert.Throws<InputException>(() => ClientIds.ParseOwnApp(value));

        Assert.Contains("your own app registration", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Client_secret_sign_in_accepts_the_app_s_own_client_id()
    {
        Assert.Equal(new Guid(OwnApp), ClientIds.ParseOwnApp(OwnApp));
        Assert.Throws<InputException>(() => ClientIds.ParseOwnApp("not-a-guid"));
    }

    [Fact]
    public void Only_the_sdk_sample_has_an_alias()
    {
        Assert.Equal("sdk-sample", ClientIds.AliasOf(ClientIds.SdkSample));
        Assert.Null(ClientIds.AliasOf(new Guid(OwnApp)));
    }
}
