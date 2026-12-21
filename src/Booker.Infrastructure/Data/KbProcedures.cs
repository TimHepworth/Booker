namespace Booker.Infrastructure.Data;

/// <summary>
/// Catalogue of every stored procedure the application calls. Each name must exist as
/// /database/stored-procedures/&lt;name&gt;.sql (checked by architecture tests).
/// </summary>
public static class KbProcedures
{
    public static class User
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_User_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_User_Update");
        public static readonly StoredProcedure Delete = new("dbo.KB_SP_User_Delete");
        public static readonly StoredProcedure GetById = new("dbo.KB_SP_User_GetById");
        public static readonly StoredProcedure GetByNormalizedUserName = new("dbo.KB_SP_User_GetByNormalizedUserName");
        public static readonly StoredProcedure GetByNormalizedEmail = new("dbo.KB_SP_User_GetByNormalizedEmail");
    }

    public static class UserClaim
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_UserClaim_List");
        public static readonly StoredProcedure Add = new("dbo.KB_SP_UserClaim_Add");
        public static readonly StoredProcedure Replace = new("dbo.KB_SP_UserClaim_Replace");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_UserClaim_Remove");
        public static readonly StoredProcedure ListUsersForClaim = new("dbo.KB_SP_UserClaim_ListUsersForClaim");
    }

    public static class UserLogin
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_UserLogin_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_UserLogin_Remove");
        public static readonly StoredProcedure List = new("dbo.KB_SP_UserLogin_List");
        public static readonly StoredProcedure Find = new("dbo.KB_SP_UserLogin_Find");
    }

    public static class UserToken
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_UserToken_Get");
        public static readonly StoredProcedure Set = new("dbo.KB_SP_UserToken_Set");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_UserToken_Remove");
    }

    public static class Role
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Role_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Role_Update");
        public static readonly StoredProcedure Delete = new("dbo.KB_SP_Role_Delete");
        public static readonly StoredProcedure GetById = new("dbo.KB_SP_Role_GetById");
        public static readonly StoredProcedure GetByNormalizedName = new("dbo.KB_SP_Role_GetByNormalizedName");
    }

    public static class UserRole
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_UserRole_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_UserRole_Remove");
        public static readonly StoredProcedure List = new("dbo.KB_SP_UserRole_List");
        public static readonly StoredProcedure ListUsersInRole = new("dbo.KB_SP_UserRole_ListUsersInRole");
    }

    public static class RoleClaim
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_RoleClaim_List");
        public static readonly StoredProcedure Add = new("dbo.KB_SP_RoleClaim_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_RoleClaim_Remove");
    }

    public static class Tenant
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Tenant_Create");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Tenant_Get");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Tenant_Update");
        public static readonly StoredProcedure IsSlugAvailable = new("dbo.KB_SP_Tenant_IsSlugAvailable");
        public static readonly StoredProcedure GetPublicProfileBySlug = new("dbo.KB_SP_Tenant_GetPublicProfileBySlug");
        public static readonly StoredProcedure ListForAdmin = new("dbo.KB_SP_Tenant_ListForAdmin");
        public static readonly StoredProcedure GetForAdmin = new("dbo.KB_SP_Tenant_GetForAdmin");
    }

    public static class TenantUser
    {
        public static readonly StoredProcedure GetMembership = new("dbo.KB_SP_TenantUser_GetMembership");
        public static readonly StoredProcedure ListForUser = new("dbo.KB_SP_TenantUser_ListForUser");
        public static readonly StoredProcedure ListMembers = new("dbo.KB_SP_TenantUser_ListMembers");
    }

    public static class UserPreference
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_UserPreference_Get");
        public static readonly StoredProcedure Set = new("dbo.KB_SP_UserPreference_Set");
    }

    public static class DataProtectionKey
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_DataProtectionKey_List");
        public static readonly StoredProcedure Store = new("dbo.KB_SP_DataProtectionKey_Store");
    }

    public static class AuditLog
    {
        public static readonly StoredProcedure Write = new("dbo.KB_SP_AuditLog_Write");
        public static readonly StoredProcedure List = new("dbo.KB_SP_AuditLog_List");
    }

    public static class TemplateVersion
    {
        public static readonly StoredProcedure Import = new("dbo.KB_SP_TemplateVersion_Import");
        public static readonly StoredProcedure Publish = new("dbo.KB_SP_TemplateVersion_Publish");
        public static readonly StoredProcedure Retire = new("dbo.KB_SP_TemplateVersion_Retire");
        public static readonly StoredProcedure Find = new("dbo.KB_SP_TemplateVersion_Find");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_TemplateVersion_Get");
        public static readonly StoredProcedure Export = new("dbo.KB_SP_TemplateVersion_Export");
    }

    public static class ReferenceData
    {
        public static readonly StoredProcedure BusinessCategoryList = new("dbo.KB_SP_BusinessCategory_List");
        public static readonly StoredProcedure IndustryList = new("dbo.KB_SP_Industry_List");
        public static readonly StoredProcedure PlatformTranslationList = new("dbo.KB_SP_PlatformTranslation_List");
        public static readonly StoredProcedure CapabilityList = new("dbo.KB_SP_Capability_List");
    }

    public static class TenantConfiguration
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_TenantConfiguration_Get");
        public static readonly StoredProcedure ApplyTemplate = new("dbo.KB_SP_Tenant_ApplyTemplate");
        public static readonly StoredProcedure SetOverride = new("dbo.KB_SP_TenantTemplateOverride_Set");
        public static readonly StoredProcedure SetTerminology = new("dbo.KB_SP_TenantTerminology_Set");
    }

    public static class CustomFieldDefinition
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_CustomFieldDefinition_List");
        public static readonly StoredProcedure Create = new("dbo.KB_SP_CustomFieldDefinition_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_CustomFieldDefinition_Update");
    }

    public static class CustomFieldValue
    {
        public static readonly StoredProcedure Set = new("dbo.KB_SP_CustomFieldValue_Set");
        public static readonly StoredProcedure ListForEntity = new("dbo.KB_SP_CustomFieldValue_ListForEntity");
    }

    public static class Location
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_Location_List");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Location_Get");
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Location_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Location_Update");
    }

    public static class LocationWorkingHours
    {
        public static readonly StoredProcedure Replace = new("dbo.KB_SP_LocationWorkingHours_Replace");
    }

    public static class LocationClosure
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_LocationClosure_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_LocationClosure_Remove");
    }

    public static class Staff
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_Staff_List");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Staff_Get");
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Staff_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Staff_Update");
    }

    public static class StaffAvailability
    {
        public static readonly StoredProcedure Replace = new("dbo.KB_SP_StaffAvailability_Replace");
    }

    public static class StaffTimeOff
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_StaffTimeOff_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_StaffTimeOff_Remove");
    }

    public static class StaffService
    {
        public static readonly StoredProcedure ReplaceForStaff = new("dbo.KB_SP_StaffService_ReplaceForStaff");
        public static readonly StoredProcedure ReplaceForService = new("dbo.KB_SP_StaffService_ReplaceForService");
        public static readonly StoredProcedure SetPrice = new("dbo.KB_SP_StaffService_SetPrice");
    }

    public static class StaffLocation
    {
        public static readonly StoredProcedure Replace = new("dbo.KB_SP_StaffLocation_Replace");
    }

    public static class ResourceType
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_ResourceType_List");
        public static readonly StoredProcedure Create = new("dbo.KB_SP_ResourceType_Create");
    }

    public static class Resource
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_Resource_List");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Resource_Get");
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Resource_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Resource_Update");
    }

    public static class ResourceAvailability
    {
        public static readonly StoredProcedure Replace = new("dbo.KB_SP_ResourceAvailability_Replace");
    }

    public static class ResourceClosure
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_ResourceClosure_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_ResourceClosure_Remove");
    }

    public static class ServiceCategory
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_ServiceCategory_List");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_ServiceCategory_Save");
        public static readonly StoredProcedure Delete = new("dbo.KB_SP_ServiceCategory_Delete");
    }

    public static class Service
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_Service_List");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Service_Get");
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Service_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Service_Update");
    }

    public static class Customer
    {
        public static readonly StoredProcedure Search = new("dbo.KB_SP_Customer_Search");
        public static readonly StoredProcedure SavePublic = new("dbo.KB_SP_Customer_SavePublic");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Customer_Get");
        public static readonly StoredProcedure History = new("dbo.KB_SP_Customer_History");
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Customer_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Customer_Update");
        public static readonly StoredProcedure SetArchived = new("dbo.KB_SP_Customer_SetArchived");
        public static readonly StoredProcedure SetSmsOptOut = new("dbo.KB_SP_Customer_SetSmsOptOut");
    }

    public static class CustomerContact
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_CustomerContact_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_CustomerContact_Remove");
    }

    public static class CustomerNote
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_CustomerNote_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_CustomerNote_Remove");
    }

    public static class ServiceRecipient
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_ServiceRecipient_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_ServiceRecipient_Update");
    }

    public static class Onboarding
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Onboarding_Get");
        public static readonly StoredProcedure SetStep = new("dbo.KB_SP_Onboarding_SetStep");
    }

    public static class ServiceResource
    {
        public static readonly StoredProcedure Replace = new("dbo.KB_SP_ServiceResource_Replace");
    }

    public static class Appointment
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_Appointment_Create");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_Appointment_Update");
        public static readonly StoredProcedure ChangeStatus = new("dbo.KB_SP_Appointment_ChangeStatus");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_Appointment_Get");
        public static readonly StoredProcedure CheckConflicts = new("dbo.KB_SP_Appointment_CheckConflicts");
        public static readonly StoredProcedure ReleaseExpiredHolds = new("dbo.KB_SP_Appointment_ReleaseExpiredHolds");
        public static readonly StoredProcedure ListForDiary = new("dbo.KB_SP_Appointment_ListForDiary");
        public static readonly StoredProcedure ListPublicSessions = new("dbo.KB_SP_Appointment_ListPublicSessions");
    }

    public static class AppointmentAttendee
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_AppointmentAttendee_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_AppointmentAttendee_Remove");
        public static readonly StoredProcedure SetAttendance = new("dbo.KB_SP_AppointmentAttendee_SetAttendance");
    }

    public static class AppointmentLink
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_AppointmentLink_Add");
        public static readonly StoredProcedure List = new("dbo.KB_SP_AppointmentLink_List");
    }

    public static class RecurrenceRule
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_RecurrenceRule_Create");
        public static readonly StoredProcedure Attach = new("dbo.KB_SP_RecurrenceRule_Attach");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_RecurrenceRule_Get");
        public static readonly StoredProcedure SetMaterialised = new("dbo.KB_SP_RecurrenceRule_SetMaterialised");
        public static readonly StoredProcedure End = new("dbo.KB_SP_RecurrenceRule_End");
        public static readonly StoredProcedure ListDue = new("dbo.KB_SP_RecurrenceRule_ListDue");
    }

    public static class RecurrenceExceptionDate
    {
        public static readonly StoredProcedure Set = new("dbo.KB_SP_RecurrenceException_Set");
    }

    public static class WaitingList
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_WaitingList_Add");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_WaitingList_Get");
        public static readonly StoredProcedure ListOpen = new("dbo.KB_SP_WaitingList_ListOpen");
        public static readonly StoredProcedure Offer = new("dbo.KB_SP_WaitingList_Offer");
        public static readonly StoredProcedure Close = new("dbo.KB_SP_WaitingList_Close");
        public static readonly StoredProcedure ExpireOffers = new("dbo.KB_SP_WaitingList_ExpireOffers");
    }

    public static class ServicePackage
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_ServicePackage_List");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_ServicePackage_Save");
    }

    public static class CustomerPackage
    {
        public static readonly StoredProcedure Sell = new("dbo.KB_SP_CustomerPackage_Sell");
        public static readonly StoredProcedure ListForCustomer = new("dbo.KB_SP_CustomerPackage_ListForCustomer");
        public static readonly StoredProcedure Redeem = new("dbo.KB_SP_CustomerPackage_Redeem");
        public static readonly StoredProcedure Return = new("dbo.KB_SP_CustomerPackage_Return");
    }

    public static class ServiceArea
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_ServiceArea_List");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_ServiceArea_Save");
        public static readonly StoredProcedure Match = new("dbo.KB_SP_ServiceArea_Match");
    }

    public static class SchedulePeriod
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_SchedulePeriod_List");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_SchedulePeriod_Save");
    }

    public static class ResourceCombination
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_ResourceCombination_List");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_ResourceCombination_Save");
    }

    public static class AppointmentStatus
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_AppointmentStatus_List");
    }

    public static class Availability
    {
        public static readonly StoredProcedure GetContext = new("dbo.KB_SP_Availability_GetContext");
    }

    public static class OutboxEvent
    {
        public static readonly StoredProcedure ListPending = new("dbo.KB_SP_OutboxEvent_ListPending");
    }
    public static class Entitlement
    {
        public static readonly StoredProcedure ListForTenant = new("dbo.KB_SP_Entitlement_ListForTenant");
    }

    public static class SubscriptionPlan
    {
        public static readonly StoredProcedure ListPublic = new("dbo.KB_SP_SubscriptionPlan_ListPublic");
        public static readonly StoredProcedure ListForAdmin = new("dbo.KB_SP_SubscriptionPlan_ListForAdmin");
        public static readonly StoredProcedure Update = new("dbo.KB_SP_SubscriptionPlan_Update");
    }

    public static class SubscriptionUsage
    {
        public static readonly StoredProcedure Consume = new("dbo.KB_SP_SubscriptionUsage_Consume");
        public static readonly StoredProcedure GetSummary = new("dbo.KB_SP_SubscriptionUsage_GetSummary");
    }

    public static class SubscriptionLimit
    {
        /// <summary>Called by the staff, location and resource procedures, not by the application.</summary>
        public static readonly StoredProcedure Ensure = new("dbo.KB_SP_SubscriptionLimit_Ensure");
        public static readonly StoredProcedure Remediate = new("dbo.KB_SP_SubscriptionLimit_Remediate");
    }

    public static class TenantSubscription
    {
        public static readonly StoredProcedure ChangePlan = new("dbo.KB_SP_TenantSubscription_ChangePlan");
        public static readonly StoredProcedure ApplyStripe = new("dbo.KB_SP_TenantSubscription_ApplyStripe");
    }

    public static class TenantEntitlementOverride
    {
        public static readonly StoredProcedure Save = new("dbo.KB_SP_TenantEntitlementOverride_Save");
        public static readonly StoredProcedure Delete = new("dbo.KB_SP_TenantEntitlementOverride_Delete");
    }

    public static class StripeCustomer
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_StripeCustomer_Get");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_StripeCustomer_Save");
    }

    public static class ConnectedAccount
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_ConnectedAccount_Get");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_ConnectedAccount_Save");
        public static readonly StoredProcedure UpdateStatus = new("dbo.KB_SP_ConnectedAccount_UpdateStatus");
    }

    public static class StripeWebhookEvent
    {
        public static readonly StoredProcedure Receive = new("dbo.KB_SP_StripeWebhookEvent_Receive");
        public static readonly StoredProcedure Claim = new("dbo.KB_SP_StripeWebhookEvent_Claim");
        public static readonly StoredProcedure Complete = new("dbo.KB_SP_StripeWebhookEvent_Complete");
        public static readonly StoredProcedure Fail = new("dbo.KB_SP_StripeWebhookEvent_Fail");
        public static readonly StoredProcedure ListForAdmin = new("dbo.KB_SP_StripeWebhookEvent_ListForAdmin");
        public static readonly StoredProcedure Requeue = new("dbo.KB_SP_StripeWebhookEvent_Requeue");
    }

    public static class BillingInvoice
    {
        public static readonly StoredProcedure Save = new("dbo.KB_SP_BillingInvoice_Save");
        public static readonly StoredProcedure ListForTenant = new("dbo.KB_SP_BillingInvoice_ListForTenant");
    }

    public static class SubscriptionPlanPrice
    {
        public static readonly StoredProcedure SetStripeIds = new("dbo.KB_SP_SubscriptionPlanPrice_SetStripeIds");
        public static readonly StoredProcedure GetForCheckout = new("dbo.KB_SP_SubscriptionPlanPrice_GetForCheckout");
        public static readonly StoredProcedure Add = new("dbo.KB_SP_SubscriptionPlanPrice_Add");
    }

    public static class PaymentCheckout
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_PaymentCheckout_Create");
        public static readonly StoredProcedure SetSession = new("dbo.KB_SP_PaymentCheckout_SetSession");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_PaymentCheckout_Get");
        public static readonly StoredProcedure GetBySession = new("dbo.KB_SP_PaymentCheckout_GetBySession");
        public static readonly StoredProcedure RecordPayment = new("dbo.KB_SP_PaymentCheckout_RecordPayment");
        public static readonly StoredProcedure SetStatus = new("dbo.KB_SP_PaymentCheckout_SetStatus");
        public static readonly StoredProcedure ListStale = new("dbo.KB_SP_PaymentCheckout_ListStale");
    }

    public static class AppointmentPayment
    {
        public static readonly StoredProcedure ListForTenant = new("dbo.KB_SP_AppointmentPayment_ListForTenant");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_AppointmentPayment_Get");
    }

    public static class PaymentRefund
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_PaymentRefund_Create");
        public static readonly StoredProcedure SetStripe = new("dbo.KB_SP_PaymentRefund_SetStripe");
        public static readonly StoredProcedure ApplyStripe = new("dbo.KB_SP_PaymentRefund_ApplyStripe");
        public static readonly StoredProcedure ListForPayment = new("dbo.KB_SP_PaymentRefund_ListForPayment");
    }

    public static class SmsWallet
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_SmsWallet_Get");
        public static readonly StoredProcedure Reserve = new("dbo.KB_SP_SmsWallet_Reserve");
        public static readonly StoredProcedure Consume = new("dbo.KB_SP_SmsWallet_Consume");
        public static readonly StoredProcedure Release = new("dbo.KB_SP_SmsWallet_Release");
        public static readonly StoredProcedure SettleUsage = new("dbo.KB_SP_SmsWallet_SettleUsage");
        public static readonly StoredProcedure Adjust = new("dbo.KB_SP_SmsWallet_Adjust");
        public static readonly StoredProcedure ListTransactions = new("dbo.KB_SP_SmsWallet_ListTransactions");
        public static readonly StoredProcedure Reconcile = new("dbo.KB_SP_SmsWallet_Reconcile");
        public static readonly StoredProcedure ReleaseExpired = new("dbo.KB_SP_SmsWallet_ReleaseExpired");
        public static readonly StoredProcedure ListForAdmin = new("dbo.KB_SP_SmsWallet_ListForAdmin");
    }

    public static class SmsCreditPackage
    {
        public static readonly StoredProcedure ListAvailable = new("dbo.KB_SP_SmsCreditPackage_ListAvailable");
        public static readonly StoredProcedure ListForAdmin = new("dbo.KB_SP_SmsCreditPackage_ListForAdmin");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_SmsCreditPackage_Save");
    }

    public static class SmsCreditPackagePrice
    {
        public static readonly StoredProcedure SetStripeIds = new("dbo.KB_SP_SmsCreditPackagePrice_SetStripeIds");
        public static readonly StoredProcedure Add = new("dbo.KB_SP_SmsCreditPackagePrice_Add");
    }

    public static class SmsCreditPurchase
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_SmsCreditPurchase_Create");
        public static readonly StoredProcedure SetSession = new("dbo.KB_SP_SmsCreditPurchase_SetSession");
        public static readonly StoredProcedure Get = new("dbo.KB_SP_SmsCreditPurchase_Get");
        public static readonly StoredProcedure ListForTenant = new("dbo.KB_SP_SmsCreditPurchase_ListForTenant");
        public static readonly StoredProcedure Complete = new("dbo.KB_SP_SmsCreditPurchase_Complete");
        public static readonly StoredProcedure Expire = new("dbo.KB_SP_SmsCreditPurchase_Expire");
        public static readonly StoredProcedure ApplyRefund = new("dbo.KB_SP_SmsCreditPurchase_ApplyRefund");
        public static readonly StoredProcedure SetPaymentIntent = new("dbo.KB_SP_SmsCreditPurchase_SetPaymentIntent");
        public static readonly StoredProcedure CompletePaymentIntent = new("dbo.KB_SP_SmsCreditPurchase_CompletePaymentIntent");
        public static readonly StoredProcedure FailPaymentIntent = new("dbo.KB_SP_SmsCreditPurchase_FailPaymentIntent");
        public static readonly StoredProcedure Abandon = new("dbo.KB_SP_SmsCreditPurchase_Abandon");
    }

    public static class Notification
    {
        public static readonly StoredProcedure ScheduleFromOutbox = new("dbo.KB_SP_Notification_ScheduleFromOutbox");
        public static readonly StoredProcedure PlanReminders = new("dbo.KB_SP_Notification_PlanReminders");
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Mirrors the KB_NotificationQueue table and its procedures.")]
    public static class NotificationQueue
    {
        public static readonly StoredProcedure Claim = new("dbo.KB_SP_NotificationQueue_Claim");
        public static readonly StoredProcedure GetSmsContext = new("dbo.KB_SP_NotificationQueue_GetSmsContext");
        public static readonly StoredProcedure GetEmailContext = new("dbo.KB_SP_NotificationQueue_GetEmailContext");
        public static readonly StoredProcedure Complete = new("dbo.KB_SP_NotificationQueue_Complete");
        public static readonly StoredProcedure Retry = new("dbo.KB_SP_NotificationQueue_Retry");
        public static readonly StoredProcedure ListForTenant = new("dbo.KB_SP_NotificationQueue_ListForTenant");
        public static readonly StoredProcedure ListFailures = new("dbo.KB_SP_NotificationQueue_ListFailures");
    }

    public static class NotificationTemplate
    {
        public static readonly StoredProcedure ListForTenant = new("dbo.KB_SP_NotificationTemplate_ListForTenant");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_NotificationTemplate_Save");
    }

    public static class SmsSettings
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_SmsSettings_Get");
        public static readonly StoredProcedure Save = new("dbo.KB_SP_SmsSettings_Save");
    }

    public static class SmsReminderRule
    {
        public static readonly StoredProcedure Add = new("dbo.KB_SP_SmsReminderRule_Add");
        public static readonly StoredProcedure Remove = new("dbo.KB_SP_SmsReminderRule_Remove");
    }

    public static class SmsBalanceNotification
    {
        public static readonly StoredProcedure SetThresholds = new("dbo.KB_SP_SmsBalanceNotification_SetThresholds");
        public static readonly StoredProcedure EvaluateAll = new("dbo.KB_SP_SmsBalanceNotification_EvaluateAll");
    }

    public static class SmsMessage
    {
        public static readonly StoredProcedure Create = new("dbo.KB_SP_SmsMessage_Create");
        public static readonly StoredProcedure SetStatus = new("dbo.KB_SP_SmsMessage_SetStatus");
        public static readonly StoredProcedure ApplyProviderStatus = new("dbo.KB_SP_SmsMessage_ApplyProviderStatus");
        public static readonly StoredProcedure MarkSettled = new("dbo.KB_SP_SmsMessage_MarkSettled");
        public static readonly StoredProcedure ListUnsettled = new("dbo.KB_SP_SmsMessage_ListUnsettled");
    }

    public static class SmsAutoTopUp
    {
        public static readonly StoredProcedure Configure = new("dbo.KB_SP_SmsAutoTopUp_Configure");
        public static readonly StoredProcedure SetPaymentMethod = new("dbo.KB_SP_SmsAutoTopUp_SetPaymentMethod");
        public static readonly StoredProcedure Begin = new("dbo.KB_SP_SmsAutoTopUp_Begin");
    }

    public static class Dashboard
    {
        public static readonly StoredProcedure GetSummary = new("dbo.KB_SP_Dashboard_GetSummary");
    }

    public static class PlatformAdministrator
    {
        public static readonly StoredProcedure Grant = new("dbo.KB_SP_PlatformAdministrator_Grant");
    }

    public static class PlatformStatistics
    {
        public static readonly StoredProcedure Get = new("dbo.KB_SP_PlatformStatistics_Get");
    }

    public static class PlatformTransaction
    {
        public static readonly StoredProcedure List = new("dbo.KB_SP_PlatformTransaction_List");
    }

    public static class SubscriptionPlanFeature
    {
        public static readonly StoredProcedure Save = new("dbo.KB_SP_SubscriptionPlanFeature_Save");
    }

    public static class TemplateCatalog
    {
        public static readonly StoredProcedure ListForAdmin = new("dbo.KB_SP_TemplateCatalog_ListForAdmin");
    }

    public static class Industry
    {
        public static readonly StoredProcedure SetActive = new("dbo.KB_SP_Industry_SetActive");
    }

    public static class BusinessCategory
    {
        public static readonly StoredProcedure SetActive = new("dbo.KB_SP_BusinessCategory_SetActive");
    }

    public static class Health
    {
        public static readonly StoredProcedure Check = new("dbo.KB_SP_Health_Check");
    }

    public static class PaymentReconciliation
    {
        public static readonly StoredProcedure Check = new("dbo.KB_SP_PaymentReconciliation_Check");
    }
}
