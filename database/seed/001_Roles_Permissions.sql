-- Reference data: tenant roles, permissions and default role permissions. Idempotent.
MERGE dbo.KB_Roles AS target
USING (VALUES (1, 'BusinessOwner', 10), (2, 'BusinessManager', 20), (3, 'Receptionist', 30),
              (4, 'StaffMember', 40), (5, 'ReadOnly', 50)) AS source (RoleId, Code, SortOrder)
   ON target.RoleId = source.RoleId
WHEN MATCHED THEN UPDATE SET Code = source.Code, SortOrder = source.SortOrder
WHEN NOT MATCHED THEN INSERT (RoleId, Code, SortOrder) VALUES (source.RoleId, source.Code, source.SortOrder);

MERGE dbo.KB_Permissions AS target
USING (VALUES
    (1,  'Business.Manage',      'Business'),
    (2,  'Staff.Manage',         'Staff'),
    (3,  'Customers.View',       'Customers'),
    (4,  'Customers.Manage',     'Customers'),
    (5,  'Services.Manage',      'Services'),
    (6,  'Appointments.View',    'Appointments'),
    (7,  'Appointments.Manage',  'Appointments'),
    (8,  'Resources.Manage',     'Resources'),
    (9,  'Subscription.Manage',  'Billing'),
    (10, 'Sms.Purchase',         'Sms'),
    (11, 'Financial.Manage',     'Billing'),
    (12, 'Reports.View',         'Reports')
) AS source (PermissionId, Code, Area)
   ON target.PermissionId = source.PermissionId
WHEN MATCHED THEN UPDATE SET Code = source.Code, Area = source.Area
WHEN NOT MATCHED THEN INSERT (PermissionId, Code, Area) VALUES (source.PermissionId, source.Code, source.Area);

DECLARE @RolePermissions TABLE (RoleId SMALLINT, PermissionId SMALLINT);
-- BusinessOwner: everything
INSERT @RolePermissions SELECT 1, PermissionId FROM dbo.KB_Permissions;
-- BusinessManager: everything except subscription, SMS purchases and financial settings
INSERT @RolePermissions SELECT 2, PermissionId FROM dbo.KB_Permissions WHERE PermissionId NOT IN (9, 10, 11);
-- Receptionist: customers and appointments
INSERT @RolePermissions VALUES (3, 3), (3, 4), (3, 6), (3, 7);
-- StaffMember: view customers, manage appointments
INSERT @RolePermissions VALUES (4, 3), (4, 6), (4, 7);
-- ReadOnly: view only
INSERT @RolePermissions VALUES (5, 3), (5, 6), (5, 12);

MERGE dbo.KB_RolePermissions AS target
USING @RolePermissions AS source ON target.RoleId = source.RoleId AND target.PermissionId = source.PermissionId
WHEN NOT MATCHED BY TARGET THEN INSERT (RoleId, PermissionId) VALUES (source.RoleId, source.PermissionId)
WHEN NOT MATCHED BY SOURCE THEN DELETE;
