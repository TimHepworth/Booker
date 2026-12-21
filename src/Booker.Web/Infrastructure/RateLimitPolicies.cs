namespace Booker.Web.Infrastructure;

public static class RateLimitPolicies
{
    /// <summary>Login, registration, password reset and confirmation resend (per client IP).</summary>
    public const string Authentication = "authentication";

    /// <summary>Public booking pages and time searches (per client IP).</summary>
    public const string PublicBookingRead = "public-booking-read";

    /// <summary>Public booking form posts: review, confirm and cancel (per client IP).</summary>
    public const string PublicBookingWrite = "public-booking-write";
}
