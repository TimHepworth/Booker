using Booker.Application.Booking;
using Booker.Application.Abstractions;
using Booker.Application.Auditing;
using Booker.Application.Configuration;
using Booker.Application.Management;
using Booker.Application.Preferences;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Booker.Domain.Identity;
using Booker.Infrastructure.Data;
using Booker.Infrastructure.DataProtection;
using Booker.Infrastructure.Email;
using Booker.Infrastructure.Identity;
using Booker.Infrastructure.Repositories;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Booker.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBookerInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .Configure(o =>
            {
                var connectionString = configuration.GetConnectionString("Booker");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    o.ConnectionString = connectionString;
                }
            })
            .Validate(o => !string.IsNullOrWhiteSpace(o.ConnectionString), "ConnectionStrings:Booker is required.")
            .ValidateOnStart();

        services.AddScoped<SqlSession>();
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<SqlSession>());
        services.AddScoped<IDatabaseExecutor, SqlDatabaseExecutor>();

        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<ITenantMembershipRepository, TenantMembershipRepository>();
        services.AddScoped<IUserPreferenceRepository, UserPreferenceRepository>();
        services.AddScoped<IAuditLogWriter, AuditLogWriter>();
        services.AddScoped<ITemplateRepository, TemplateRepository>();
        services.AddScoped<IReferenceDataRepository, ReferenceDataRepository>();
        services.AddScoped<ITenantConfigurationRepository, TenantConfigurationRepository>();
        services.AddScoped<ICustomFieldRepository, CustomFieldRepository>();

        // Business management (Phase 3).
        services.AddScoped<ILocationRepository, LocationRepository>();
        services.AddScoped<IStaffRepository, StaffRepository>();
        services.AddScoped<IResourceRepository, ResourceRepository>();
        services.AddScoped<IServiceRepository, ServiceRepository>();
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<IOnboardingRepository, OnboardingRepository>();
        services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        services.AddScoped<Application.PublicBooking.IPublicBookingRepository, PublicBookingRepository>();
        services.AddScoped<IAvailabilityRepository, AvailabilityRepository>();
        services.AddScoped<Booker.Application.Diary.IDiaryRepository, DiaryRepository>();
        services.AddScoped<IAppointmentStatusRepository, AppointmentStatusRepository>();
        services.AddScoped<IRecurrenceRepository, RecurrenceRepository>();
        services.AddScoped<IWaitingListRepository, WaitingListRepository>();
        services.AddScoped<ICustomerPackageRepository, CustomerPackageRepository>();
        services.AddScoped<AppointmentLinkRepository>();
        services.AddScoped<IAppointmentLinkRepository>(sp => sp.GetRequiredService<AppointmentLinkRepository>());
        services.AddScoped<IAttendanceRepository>(sp => sp.GetRequiredService<AppointmentLinkRepository>());
        services.AddScoped<IServiceAreaRepository, ServiceAreaRepository>();
        services.AddScoped<ISchedulePeriodRepository, SchedulePeriodRepository>();
        services.AddScoped<IServicePackageRepository, ServicePackageRepository>();
        services.AddScoped<IResourceCombinationRepository, ResourceCombinationRepository>();
        services.AddScoped<Booker.Application.Entitlements.ISubscriptionRepository, SubscriptionRepository>();
        services.AddScoped<Booker.Application.Payments.IPaymentRepository, PaymentRepository>();
        services.AddScoped<Booker.Application.Sms.ISmsWalletRepository, SmsWalletRepository>();
        services.Configure<Booker.Application.Sms.SmsOptions>(configuration.GetSection(Booker.Application.Sms.SmsOptions.Section));

        // Stripe (Phase 10): keys from configuration; billing and payments are on only when a secret key is set.
        services.Configure<Stripe.StripeKeys>(configuration.GetSection(Booker.Application.Payments.StripeCommerceOptions.Section));
        services.Configure<Booker.Application.Payments.StripeCommerceOptions>(configuration.GetSection(Booker.Application.Payments.StripeCommerceOptions.Section));
        services.PostConfigure<Booker.Application.Payments.StripeCommerceOptions>(o =>
            o.Enabled = !string.IsNullOrWhiteSpace(configuration[Booker.Application.Payments.StripeCommerceOptions.Section + ":SecretKey"]));
        services.AddSingleton<Stripe.StripeGateway>();
        services.AddSingleton<Booker.Application.Payments.IStripeBillingGateway>(sp => sp.GetRequiredService<Stripe.StripeGateway>());
        services.AddSingleton<Booker.Application.Payments.IConnectedAccountGateway>(sp => sp.GetRequiredService<Stripe.StripeGateway>());
        services.AddSingleton<Booker.Application.Payments.ICustomerPaymentGateway>(sp => sp.GetRequiredService<Stripe.StripeGateway>());
        services.AddSingleton<Booker.Application.Payments.ICreditPurchaseGateway>(sp => sp.GetRequiredService<Stripe.StripeGateway>());
        services.AddSingleton<Booker.Application.Payments.IStripeWebhookVerifier, Stripe.StripeWebhookVerifier>();

        // SMS notifications (Phase 12): Twilio when its credentials are configured, otherwise an in-memory provider.
        services.AddScoped<Booker.Application.Notifications.INotificationRepository, NotificationRepository>();
        services.Configure<Booker.Application.Notifications.NotificationOptions>(configuration.GetSection(Booker.Application.Notifications.NotificationOptions.Section));
        services.Configure<Sms.TwilioOptions>(configuration.GetSection(Sms.TwilioOptions.Section));
        if (!string.IsNullOrWhiteSpace(configuration[Sms.TwilioOptions.Section + ":AccountSid"]))
        {
            services.AddHttpClient<Booker.Application.Notifications.ISmsProvider, Sms.TwilioSmsProvider>(c => c.Timeout = TimeSpan.FromSeconds(30));
        }
        else
        {
            services.AddSingleton<Sms.DevelopmentSmsProvider>();
            services.AddSingleton<Booker.Application.Notifications.ISmsProvider>(sp => sp.GetRequiredService<Sms.DevelopmentSmsProvider>());
        }

        // Dashboard and platform administration (Phase 13).
        services.AddScoped<Booker.Application.Dashboard.IDashboardRepository, DashboardRepository>();
        services.AddScoped<Booker.Application.Administration.IAdministrationRepository, AdministrationRepository>();
        services.AddScoped<Booker.Application.Payments.IPaymentReconciliationRepository, PaymentReconciliationRepository>();

        services.AddScoped<IUserStore<BookerUser>, BookerUserStore>();
        services.AddScoped<IRoleStore<BookerRole>, BookerRoleStore>();

        // Email (Phase 15): an SMTP relay when one is configured, otherwise the development mailbox.
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.Section));
        services.AddSingleton<DevelopmentMailbox>();
        if (!string.IsNullOrWhiteSpace(configuration[EmailOptions.Section + ":Smtp:Host"]))
        {
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }
        else
        {
            services.AddSingleton<IEmailSender, DevelopmentEmailSender>();
        }

        // Data protection key ring in SQL Server (ADR-009).
        services.AddSingleton<SqlXmlRepository>();
        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp =>
            new ConfigureOptions<KeyManagementOptions>(o => o.XmlRepository = sp.GetRequiredService<SqlXmlRepository>()));

        return services;
    }
}
