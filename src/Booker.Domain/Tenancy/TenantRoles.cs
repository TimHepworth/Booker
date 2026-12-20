namespace Booker.Domain.Tenancy;

/// <summary>Stable codes of the per-business roles seeded in KB_Roles.</summary>
public static class TenantRoles
{
    public const string BusinessOwner = "BusinessOwner";
    public const string BusinessManager = "BusinessManager";
    public const string Receptionist = "Receptionist";
    public const string StaffMember = "StaffMember";
    public const string ReadOnly = "ReadOnly";
}
