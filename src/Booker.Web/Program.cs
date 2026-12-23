using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using Booker.Application;
using Booker.Domain.Identity;
using Booker.Infrastructure;
using Booker.Web.Authorization;
using Booker.Web.Infrastructure;
using Booker.Web.Localization;
using Booker.Web.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.WebEncoders;

var builder = WebApplication.CreateBuilder(args);

// Cookies are always Secure outside Development (local HTTP runs need SameAsRequest).
var cookieSecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

builder.Services.AddBookerApplication();
builder.Services.AddBookerInfrastructure(builder.Configuration);
builder.Services.AddBookerLocalization(builder.Configuration);
builder.Services.AddSingleton<Booker.Application.Configuration.IPlatformTerminology, Booker.Web.Configuration.ResourcePlatformTerminology>();
builder.Services.AddScoped<Booker.Web.Configuration.CurrentConfiguration>();
builder.Services.AddScoped<Booker.Web.Configuration.ConfigurationViewReader>();
builder.Services.AddScoped<Booker.Web.Configuration.IndustryCatalogueReader>();
builder.Services.AddMemoryCache();
builder.Services.AddHostedService<Booker.Web.Infrastructure.BookingMaintenanceWorker>();
builder.Services.AddSingleton<Booker.Web.Infrastructure.StripeWorkSignal>();
builder.Services.AddHostedService<Booker.Web.Infrastructure.StripeWorker>();
builder.Services.AddHostedService<Booker.Web.Infrastructure.StripePriceSync>();
builder.Services.AddHostedService<Booker.Web.Infrastructure.SmsWalletWorker>();
builder.Services.AddHostedService<Booker.Web.Infrastructure.NotificationWorker>();
builder.Services.AddHostedService<Booker.Web.Infrastructure.PaymentReconciliationWorker>();

// Liveness (the process answers) and readiness (the database answers through a stored procedure) for the host's
// probes and deployment verification (DEPLOYMENT.md §6).
builder.Services.AddHealthChecks().AddCheck<Booker.Web.Infrastructure.DatabaseHealthCheck>("database", tags: ["ready"]);

// Behind a load balancer or App Service front end, take the client address and scheme from X-Forwarded-* headers.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var proxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
    if (proxies.Length > 0)
    {
        foreach (var proxy in proxies)
        {
            o.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
        }
    }
    else
    {
        // The platform's front end is the only way in (App Service, container apps): trust it, whatever its address.
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    }
});

// Render French (and other non-ASCII) text directly instead of as numeric HTML entities.
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
builder.Services.AddHttpContextAccessor();

builder.Services
    .AddControllersWithViews(o =>
    {
        o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
        o.Filters.Add(new Booker.Web.Infrastructure.BookerExceptionFilter());
    })
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(o =>
        o.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));

builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "RequestVerificationToken";
    o.Cookie.SecurePolicy = cookieSecurePolicy;
});

// Identity with custom ADO.NET stores (no Entity Framework).
builder.Services
    .AddIdentityCore<BookerUser>(o =>
    {
        o.User.RequireUniqueEmail = true;
        o.SignIn.RequireConfirmedEmail = true;
        o.Password.RequiredLength = 10;
        o.Password.RequireNonAlphanumeric = false;
        o.Password.RequireUppercase = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireDigit = true;
        o.Lockout.AllowedForNewUsers = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<BookerRole>()
    .AddSignInManager()
    .AddDefaultTokenProviders()
    .AddClaimsPrincipalFactory<BookerClaimsPrincipalFactory>();

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/login";
    o.LogoutPath = "/logout";
    o.AccessDeniedPath = "/access-denied";
    o.Cookie.Name = ".KeyBooker.Auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = cookieSecurePolicy;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.SlidingExpiration = true;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
});
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(10));

builder.Services.AddDataProtection().SetApplicationName("Booker").ProtectKeysFromConfiguration(builder.Configuration);

builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddAuthorization();

var authPermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 10);
var authWindow = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:AuthWindowSeconds", 60));
var publicReadLimit = builder.Configuration.GetValue("RateLimiting:PublicBookingReadPermitLimit", 120);
var publicWriteLimit = builder.Configuration.GetValue("RateLimiting:PublicBookingWritePermitLimit", 20);
var publicWindow = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:PublicBookingWindowSeconds", 60));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(RateLimitPolicies.Authentication, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitLimit, Window = authWindow, QueueLimit = 0 }));
    o.AddPolicy(RateLimitPolicies.PublicBookingRead, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = publicReadLimit, Window = publicWindow, QueueLimit = 0 }));
    o.AddPolicy(RateLimitPolicies.PublicBookingWrite, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = publicWriteLimit, Window = publicWindow, QueueLimit = 0 }));
});

builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));

var app = builder.Build();

// Production configuration check (Phase 15): stop now, with the setting named, rather than fail in front of a customer.
ProductionReadiness.Enforce(app.Configuration, app.Environment, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Booker.Startup"));

if (app.Configuration.GetValue("ForwardedHeaders:Enabled", false))
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/status/{0}");
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
// After authentication, so the signed-in user's saved language wins over the browser's (spec §20).
app.UseRequestLocalization();
app.UseMiddleware<TenantContextMiddleware>();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });
app.MapStaticAssets();
app.MapControllers();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();

await app.RunAsync().ConfigureAwait(false);

/// <summary>Entry point marker for WebApplicationFactory in tests.</summary>
public partial class Program;
