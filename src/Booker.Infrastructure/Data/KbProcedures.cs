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
    }

    public static class TenantUser
    {
        public static readonly StoredProcedure GetMembership = new("dbo.KB_SP_TenantUser_GetMembership");
        public static readonly StoredProcedure ListForUser = new("dbo.KB_SP_TenantUser_ListForUser");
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
}
