namespace Booker.Domain.Tenancy;

/// <summary>Stable permission codes seeded in KB_Permissions.</summary>
public static class Permissions
{
    public const string BusinessManage = "Business.Manage";
    public const string StaffManage = "Staff.Manage";
    public const string CustomersView = "Customers.View";
    public const string CustomersManage = "Customers.Manage";
    public const string ServicesManage = "Services.Manage";
    public const string AppointmentsView = "Appointments.View";
    public const string AppointmentsManage = "Appointments.Manage";
    public const string ResourcesManage = "Resources.Manage";
    public const string SubscriptionManage = "Subscription.Manage";
    public const string SmsPurchase = "Sms.Purchase";
    public const string FinancialManage = "Financial.Manage";
    public const string ReportsView = "Reports.View";

    public static IReadOnlyList<string> All { get; } =
    [
        BusinessManage, StaffManage, CustomersView, CustomersManage, ServicesManage, AppointmentsView,
        AppointmentsManage, ResourcesManage, SubscriptionManage, SmsPurchase, FinancialManage, ReportsView
    ];
}
