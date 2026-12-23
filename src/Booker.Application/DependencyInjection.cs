using Booker.Application.Abstractions;
using Booker.Application.Booking;
using Booker.Application.Configuration;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddBookerApplication(this IServiceCollection services)
    {
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantRegistrationService>();
        services.AddScoped<BusinessSwitchService>();

        // Templates and configuration (Phase 2). The subscription filter switches off what the plan does not include (Phase 9).
        services.AddSingleton<TemplateValidator>();
        services.AddScoped<ICapabilityFilter, Entitlements.EntitlementCapabilityFilter>();
        services.AddScoped<TemplateCatalog>();
        services.AddScoped<TemplateImporter>();
        services.AddScoped<ConfigurationResolver>();
        services.AddScoped<TenantConfigurationService>();
        services.AddScoped<TerminologyService>();

        // Booking engine (Phase 4). IBookingCommandGuard implementations are added by other modules (Phase 9).
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IBookingConfigurationProvider, BookingConfigurationProvider>();
        services.AddScoped<BookingPlanner>();
        services.AddScoped<AppointmentBookingService>();
        services.AddScoped<AvailabilityService>();
        services.AddScoped<PublicBooking.PublicBookingService>();

        // Advanced booking (Phase 6): built on the engine; the two guards return package sessions and offer freed
        // places to waiting lists inside the cancelling transaction.
        services.AddScoped<RecurrenceService>();
        services.AddScoped<WaitingListService>();
        services.AddScoped<PackageService>();
        services.AddScoped<AppointmentExtrasService>();
        services.AddScoped<BookingMaintenanceService>();
        services.AddScoped<IBookingCommandGuard, PackageReturnGuard>();
        services.AddScoped<IBookingCommandGuard, WaitingListOfferGuard>();

        // Subscription entitlements (Phase 9): limits and the monthly quota, enforced in the booking transaction.
        services.AddScoped<Entitlements.ISubscriptionEntitlementService, Entitlements.SubscriptionEntitlementService>();
        services.AddScoped<Entitlements.SubscriptionService>();
        services.AddScoped<IBookingCommandGuard, Entitlements.MonthlyAppointmentQuotaGuard>();
        services.AddScoped<Payments.BillingService>();
        services.AddScoped<Payments.CustomerPaymentService>();
        services.AddScoped<Payments.StripeWebhookProcessor>();
        services.AddScoped<Sms.SmsWalletService>();
        services.AddScoped<Sms.SmsCreditService>();
        services.AddScoped<Notifications.NotificationDispatcher>();
        services.AddScoped<Notifications.SmsAutomationService>();
        services.AddScoped<Notifications.SmsSettingsService>();

        // Diary (Phase 5): reads the visible range and applies moves through the engine.
        services.AddScoped<Diary.DiaryService>();

        // Dashboard and platform administration (Phase 13).
        services.AddScoped<Dashboard.DashboardService>();
        services.AddScoped<Administration.AdministrationService>();
        services.AddScoped<Payments.PaymentReconciliationService>();
        return services;
    }
}
