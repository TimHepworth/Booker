-- Reference data: platform appointment statuses with their behaviour flags, and the allowed transitions
-- (ARCHITECTURE §7.5). Templates add sub-statuses that map to one of these. Idempotent.
MERGE dbo.KB_AppointmentStatuses AS target
USING (VALUES
    -- StatusCode,  BlocksCapacity, IsTerminal, IsCancellation, CountsAsAttended, IsSystem, SortOrder
    ('Reserved',    1, 0, 0, 0, 1, 5),
    ('Pending',     1, 0, 0, 0, 1, 10),
    ('Confirmed',   1, 0, 0, 0, 1, 20),
    ('CheckedIn',   1, 0, 0, 0, 1, 30),
    ('InProgress',  1, 0, 0, 0, 1, 40),
    ('Completed',   1, 1, 0, 1, 1, 50),
    ('Cancelled',   0, 1, 1, 0, 1, 60),
    ('NoShow',      1, 1, 0, 0, 1, 70)
) AS source (StatusCode, BlocksCapacity, IsTerminal, IsCancellation, CountsAsAttended, IsSystem, SortOrder)
   ON target.StatusCode = source.StatusCode
WHEN MATCHED THEN UPDATE SET BlocksCapacity = source.BlocksCapacity, IsTerminal = source.IsTerminal, IsCancellation = source.IsCancellation,
                             CountsAsAttended = source.CountsAsAttended, IsSystem = source.IsSystem, SortOrder = source.SortOrder
WHEN NOT MATCHED THEN INSERT (StatusCode, BlocksCapacity, IsTerminal, IsCancellation, CountsAsAttended, IsSystem, SortOrder)
     VALUES (source.StatusCode, source.BlocksCapacity, source.IsTerminal, source.IsCancellation, source.CountsAsAttended, source.IsSystem, source.SortOrder);

MERGE dbo.KB_AppointmentStatusTransitions AS target
USING (VALUES
    ('Reserved',   'Pending'),
    ('Reserved',   'Confirmed'),
    ('Reserved',   'Cancelled'),
    ('Pending',    'Confirmed'),
    ('Pending',    'Cancelled'),
    ('Confirmed',  'Pending'),
    ('Confirmed',  'CheckedIn'),
    ('Confirmed',  'InProgress'),
    ('Confirmed',  'Completed'),
    ('Confirmed',  'Cancelled'),
    ('Confirmed',  'NoShow'),
    ('CheckedIn',  'Confirmed'),
    ('CheckedIn',  'InProgress'),
    ('CheckedIn',  'Completed'),
    ('CheckedIn',  'Cancelled'),
    ('InProgress', 'Completed')
) AS source (FromStatusCode, ToStatusCode)
   ON target.FromStatusCode = source.FromStatusCode AND target.ToStatusCode = source.ToStatusCode
WHEN NOT MATCHED BY TARGET THEN INSERT (FromStatusCode, ToStatusCode) VALUES (source.FromStatusCode, source.ToStatusCode)
WHEN NOT MATCHED BY SOURCE THEN DELETE;
