namespace Booker.Web.Infrastructure;

public static class RateLimitPolicies
{
    /// <summary>Login, registration, password reset and confirmation resend (per client IP).</summary>
    public const string Authentication = "authentication";
}
