using CrmGuys.Dataverse.Core.Authentication;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CrmGuys.Dataverse.Core.Tests.Authentication;

public sealed class AuthFailuresTests
{
    private static readonly Guid Tenant = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid App = new("44444444-4444-4444-4444-444444444444");

    [Theory]
    [InlineData("invalid_grant", "AADSTS65001: The user or administrator has not consented to use the application.")]
    [InlineData("access_denied", "AADSTS65004: User declined to consent to access the app.")]
    [InlineData("invalid_request", "AADSTS90094: The grant requires admin permission.")]
    [InlineData("invalid_request", "AADSTS90095: Admin consent is required for the permissions requested by this application.")]
    [InlineData("invalid_request", "AADSTS900941: Administrator consent is required. App is considered risky.")]
    public void Missing_approval_names_the_tenant_the_app_and_the_admin_consent_url(string error, string message)
    {
        var translated = AuthFailures.Translate(new MsalServiceException(error, message), App, Tenant, "dev");

        Assert.NotNull(translated);
        Assert.Equal(AuthenticationFailure.ApprovalRequired, translated.Reason);
        Assert.Equal("dev", translated.ProfileName);
        Assert.Equal(message[..message.IndexOf(':', StringComparison.Ordinal)], translated.EntraErrorCode);
        Assert.Equal(new MissingApproval(Tenant, App), translated.Approval);
        Assert.Equal(
            "https://login.microsoftonline.com/22222222-2222-2222-2222-222222222222/adminconsent?client_id=44444444-4444-4444-4444-444444444444",
            translated.Approval!.AdminConsentUrl.ToString());
        Assert.True(translated.Approval.SdkSampleIsAlternative);
    }

    [Fact]
    public void The_sdk_sample_is_no_way_past_its_own_missing_approval()
    {
        Assert.False(new MissingApproval(Tenant, ClientIds.SdkSample).SdkSampleIsAlternative);
    }

    [Fact]
    public void Cancelling_in_the_browser_is_a_cancelled_sign_in()
    {
        var translated = AuthFailures.Translate(new MsalClientException(MsalError.AuthenticationCanceledError, "User canceled authentication."), App, Tenant, "dev");

        Assert.Equal(AuthenticationFailure.SignInCancelled, translated?.Reason);
    }

    [Fact]
    public void A_refresh_that_needs_interaction_requires_signing_in_again()
    {
        var translated = AuthFailures.Translate(new MsalUiRequiredException("invalid_grant", "AADSTS70043: The refresh token has expired."), App, Tenant, "dev");

        Assert.Equal(AuthenticationFailure.SignInRequired, translated?.Reason);
        Assert.Equal("The sign-in of profile 'dev' has expired or needs interaction (AADSTS70043).", translated?.Message);
    }

    [Fact]
    public void A_cache_that_cannot_be_encrypted_is_reported_as_such()
    {
        var translated = AuthFailures.Translate(new MsalCachePersistenceException("libsecret is not available."), App, Tenant, "dev");

        Assert.Equal(AuthenticationFailure.TokenCacheUnavailable, translated?.Reason);
    }

    [Fact]
    public void Other_errors_keep_the_first_line_of_the_message_and_the_entra_code()
    {
        var error = new MsalServiceException("invalid_client", "AADSTS7000215: Invalid client secret provided.\r\nTrace ID: 1\r\nCorrelation ID: 2");

        var translated = AuthFailures.Translate(error, App, Tenant, profileName: null);

        Assert.Equal(AuthenticationFailure.Failed, translated?.Reason);
        Assert.Equal("Signing in failed: AADSTS7000215: Invalid client secret provided.", translated?.Message);
        Assert.Equal("AADSTS7000215", translated?.EntraErrorCode);
        Assert.Same(error, translated?.InnerException);
    }

    [Fact]
    public void Exceptions_that_do_not_come_from_signing_in_are_left_alone()
    {
        Assert.Null(AuthFailures.Translate(new InvalidOperationException("AADSTS65001"), App, Tenant, "dev"));
    }
}
