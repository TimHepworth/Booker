namespace Booker.Web.Localization;

/// <summary>Claim types Booker adds to the authentication cookie.</summary>
public static class BookerClaimTypes
{
    /// <summary>The active business (tenant) id. Verified against membership on every request.</summary>
    public const string TenantId = "kb:tid";

    public const string Culture = "kb:culture";

    public const string Theme = "kb:theme";

    public const string DisplayName = "kb:name";
}
