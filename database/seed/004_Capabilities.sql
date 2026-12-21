-- Reference data: the capability catalogue. Must match Booker.Domain.Configuration.CapabilityCatalog
-- (a test checks this). Adding a capability is a core engine change (spec §42). Idempotent.
MERGE dbo.KB_Capabilities AS target
USING (VALUES
    (1, 'StaffAllocation', '1.0'),
    (2, 'ResourceAllocation', '1.0'),
    (3, 'GroupSessions', '1.0'),
    (4, 'AttendanceTracking', '1.0'),
    (5, 'WaitingList', '1.0'),
    (6, 'MultipleServices', '1.0'),
    (7, 'Buffers', '1.0'),
    (8, 'TravelBuffer', '1.0'),
    (9, 'CustomerPremises', '1.0'),
    (10, 'ServiceAreas', '1.0'),
    (11, 'VariableDuration', '1.0'),
    (12, 'TimeBasedPricing', '1.0'),
    (13, 'Deposits', '1.0'),
    (14, 'Recurrence', '1.0'),
    (15, 'SessionPackages', '1.0'),
    (16, 'ServiceRecipients', '1.0'),
    (17, 'ConfidentialDetails', '1.0'),
    (18, 'OnlineMeetings', '1.0'),
    (19, 'LinkedAppointments', '1.0'),
    (20, 'JobStages', '1.0'),
    (21, 'SchedulePeriods', '1.0'),
    (22, 'CustomerHistory', '1.0')
) AS source (CapabilityId, Code, ParameterSchemaVersion)
   ON target.CapabilityId = source.CapabilityId
WHEN MATCHED THEN UPDATE SET Code = source.Code, ParameterSchemaVersion = source.ParameterSchemaVersion, IsActive = 1
WHEN NOT MATCHED THEN INSERT (CapabilityId, Code, ParameterSchemaVersion) VALUES (source.CapabilityId, source.Code, source.ParameterSchemaVersion);

MERGE dbo.KB_CapabilityFeatureRequirements AS target
USING (SELECT c.CapabilityId, r.FeatureKey
         FROM (VALUES
    ('ResourceAllocation', 'ResourceScheduling'),
    ('GroupSessions', 'GroupBookings'),
    ('WaitingList', 'WaitingLists'),
    ('Deposits', 'StripeCustomerPayments'),
    ('Deposits', 'Deposits'),
    ('Recurrence', 'RecurringAppointments'),
    ('SessionPackages', 'SessionPackages')
              ) AS r (Code, FeatureKey)
         JOIN dbo.KB_Capabilities AS c ON c.Code = r.Code) AS source
   ON target.CapabilityId = source.CapabilityId AND target.FeatureKey = source.FeatureKey
WHEN NOT MATCHED BY TARGET THEN INSERT (CapabilityId, FeatureKey) VALUES (source.CapabilityId, source.FeatureKey)
WHEN NOT MATCHED BY SOURCE THEN DELETE;
