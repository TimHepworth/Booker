CREATE OR ALTER PROCEDURE dbo.KB_SP_Appointment_CheckConflicts
    @TenantId              INT,
    @ExcludeAppointmentId  BIGINT = NULL,
    @Staff                 dbo.KB_TT_Allocation READONLY,
    @Resources             dbo.KB_TT_Allocation READONLY,
    @AllowStaffOverlap     BIT = 0,
    @Raise                 BIT = 1
AS
/*  Purpose : The authoritative conflict check (ARCHITECTURE §7.6, ADR-011). Locks the staff and resource rows
              (the capacity owners) in ascending id order, then counts overlapping active allocations of other
              appointments whose hold has not expired. A staff member or a resource of a type that is not pooled
              can hold one appointment at a time; a pooled resource can hold up to its capacity in units at once.
              Called by the create, update and status procedures inside their transaction, so the locks are held
              until they commit. Called on its own with @Raise = 0, it is a quick advisory pre-check.
    Tenancy : Tenant-scoped. Every staff and resource id must belong to @TenantId (50404 otherwise).
    Errors  : (@Raise = 1) 50400 StaffNotBookable / ResourceNotBookable; 50404; 51001 '<Staff|Resource>.<id>'
              when an exclusive owner is taken; 51002 'Resource.<id>' when a pooled resource is full.
    Result  : (@Raise = 0 only) one row per conflict: OwnerKind, OwnerId, ErrorNumber.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2 (0) = SYSUTCDATETIME();
    DECLARE @MaxBlockMinutes INT = 2880;   -- longest allowed blocked interval (CK_KB_Appointment*_Span)
    DECLARE @Locked INT;
    DECLARE @Conflicts TABLE (OwnerKind VARCHAR (10) NOT NULL, OwnerId INT NOT NULL, ErrorNumber INT NOT NULL);

    -- 1. Ownership and lock. Staff rows first, then resources, each in key order, so two bookings can never
    --    wait for each other's locks in opposite order.
    SELECT @Locked = COUNT(*)
      FROM dbo.KB_Staff AS s WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
     WHERE s.TenantId = @TenantId AND s.StaffId IN (SELECT OwnerId FROM @Staff);
    IF @Locked <> (SELECT COUNT(DISTINCT OwnerId) FROM @Staff)
        THROW 50404, N'Staff member not found.', 1;

    SELECT @Locked = COUNT(*)
      FROM dbo.KB_Resources AS r WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
     WHERE r.TenantId = @TenantId AND r.ResourceId IN (SELECT OwnerId FROM @Resources);
    IF @Locked <> (SELECT COUNT(DISTINCT OwnerId) FROM @Resources)
        THROW 50404, N'Resource not found.', 1;

    IF @Raise = 1 AND EXISTS (SELECT 1 FROM dbo.KB_Staff AS s JOIN @Staff AS n ON n.OwnerId = s.StaffId
                               WHERE s.TenantId = @TenantId AND (s.IsActive = 0 OR s.IsBookable = 0))
        THROW 50400, N'StaffNotBookable', 1;
    IF @Raise = 1 AND EXISTS (SELECT 1 FROM dbo.KB_Resources AS r JOIN @Resources AS n ON n.OwnerId = r.ResourceId
                               WHERE r.TenantId = @TenantId AND (r.IsActive = 0 OR r.IsBookable = 0))
        THROW 50400, N'ResourceNotBookable', 1;

    -- 2. Staff: exclusive.
    IF @AllowStaffOverlap = 0
        INSERT @Conflicts (OwnerKind, OwnerId, ErrorNumber)
        SELECT DISTINCT 'Staff', n.OwnerId, 51001
          FROM @Staff AS n
         WHERE EXISTS (SELECT 1 FROM dbo.KB_AppointmentStaff AS a
                        WHERE a.TenantId = @TenantId AND a.StaffId = n.OwnerId AND a.IsActive = 1
                          AND (a.HoldExpiresUtc IS NULL OR a.HoldExpiresUtc > @Now)
                          AND (@ExcludeAppointmentId IS NULL OR a.AppointmentId <> @ExcludeAppointmentId)
                          AND a.BlockStartUtc >= DATEADD (MINUTE, -@MaxBlockMinutes, n.BlockStartUtc)
                          AND a.BlockStartUtc < n.BlockEndUtc AND a.BlockEndUtc > n.BlockStartUtc);

    -- 3. Resources of a type that is not pooled: exclusive.
    INSERT @Conflicts (OwnerKind, OwnerId, ErrorNumber)
    SELECT DISTINCT 'Resource', n.OwnerId, 51001
      FROM @Resources AS n
      JOIN dbo.KB_Resources AS r ON r.TenantId = @TenantId AND r.ResourceId = n.OwnerId
      JOIN dbo.KB_ResourceTypes AS t ON t.TenantId = r.TenantId AND t.ResourceTypeId = r.ResourceTypeId
     WHERE t.IsPooled = 0
       AND EXISTS (SELECT 1 FROM dbo.KB_AppointmentResources AS a
                    WHERE a.TenantId = @TenantId AND a.ResourceId = n.OwnerId AND a.IsActive = 1
                      AND (a.HoldExpiresUtc IS NULL OR a.HoldExpiresUtc > @Now)
                      AND (@ExcludeAppointmentId IS NULL OR a.AppointmentId <> @ExcludeAppointmentId)
                      AND a.BlockStartUtc >= DATEADD (MINUTE, -@MaxBlockMinutes, n.BlockStartUtc)
                      AND a.BlockStartUtc < n.BlockEndUtc AND a.BlockEndUtc > n.BlockStartUtc);

    -- 4. Pooled resources: the units in use at every moment the new allocation covers must stay within capacity.
    --    The peak is always at the start of some allocation, so only those instants are checked.
    DECLARE @New TABLE (ResourceId INT NOT NULL, Quantity SMALLINT NOT NULL, S DATETIME2 (0) NOT NULL, E DATETIME2 (0) NOT NULL);
    INSERT @New (ResourceId, Quantity, S, E)
    SELECT n.OwnerId, n.Quantity, n.BlockStartUtc, n.BlockEndUtc
      FROM @Resources AS n
      JOIN dbo.KB_Resources AS r ON r.TenantId = @TenantId AND r.ResourceId = n.OwnerId
      JOIN dbo.KB_ResourceTypes AS t ON t.TenantId = r.TenantId AND t.ResourceTypeId = r.ResourceTypeId
     WHERE t.IsPooled = 1;

    IF EXISTS (SELECT 1 FROM @New)
    BEGIN
        DECLARE @All TABLE (ResourceId INT NOT NULL, Quantity SMALLINT NOT NULL, S DATETIME2 (0) NOT NULL, E DATETIME2 (0) NOT NULL);
        INSERT @All SELECT ResourceId, Quantity, S, E FROM @New;
        INSERT @All (ResourceId, Quantity, S, E)
        SELECT a.ResourceId, a.Quantity, a.BlockStartUtc, a.BlockEndUtc
          FROM dbo.KB_AppointmentResources AS a
         WHERE a.TenantId = @TenantId AND a.IsActive = 1
           AND (a.HoldExpiresUtc IS NULL OR a.HoldExpiresUtc > @Now)
           AND (@ExcludeAppointmentId IS NULL OR a.AppointmentId <> @ExcludeAppointmentId)
           AND EXISTS (SELECT 1 FROM @New AS n
                        WHERE n.ResourceId = a.ResourceId
                          AND a.BlockStartUtc >= DATEADD (MINUTE, -@MaxBlockMinutes, n.S)
                          AND a.BlockStartUtc < n.E AND a.BlockEndUtc > n.S);

        INSERT @Conflicts (OwnerKind, OwnerId, ErrorNumber)
        SELECT DISTINCT 'Resource', p.ResourceId, 51002
          FROM @All AS p
          JOIN dbo.KB_Resources AS r ON r.TenantId = @TenantId AND r.ResourceId = p.ResourceId
         CROSS APPLY (SELECT SUM(q.Quantity) AS Used FROM @All AS q WHERE q.ResourceId = p.ResourceId AND q.S <= p.S AND q.E > p.S) AS u
         WHERE u.Used > r.Capacity
           AND EXISTS (SELECT 1 FROM @New AS n WHERE n.ResourceId = p.ResourceId AND n.S <= p.S AND n.E > p.S);
    END

    IF @Raise = 0
    BEGIN
        SELECT OwnerKind, OwnerId, ErrorNumber FROM @Conflicts ORDER BY OwnerKind DESC, OwnerId;
        RETURN;
    END

    DECLARE @Kind VARCHAR (10), @Owner INT, @Number INT, @Message NVARCHAR (100);
    SELECT TOP (1) @Kind = OwnerKind, @Owner = OwnerId, @Number = ErrorNumber FROM @Conflicts ORDER BY OwnerKind DESC, OwnerId;
    IF @Number IS NOT NULL
    BEGIN
        SET @Message = @Kind + N'.' + CAST(@Owner AS NVARCHAR (12));
        THROW @Number, @Message, 1;
    END
END
