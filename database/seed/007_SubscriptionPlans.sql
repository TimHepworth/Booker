-- Reference data: the three public plans, the subscription features and what each plan includes (PRICING §1–§3,
-- spec §21–§22). Plan names never appear in application logic: code asks whether a feature is on or what a limit
-- is. LimitValue NULL = unlimited, subject to fair use. Idempotent.
MERGE dbo.KB_SubscriptionPlans AS target
USING (VALUES
    -- PlanId, Code,          SortOrder, IsPublic, IsRecommended, IsDefaultForNewTenants
    (1,        'Free',         10,        1,        0,             1),
    (2,        'Standard',     20,        1,        1,             0),
    (3,        'Professional', 30,        1,        0,             0)
) AS source (PlanId, Code, SortOrder, IsPublic, IsRecommended, IsDefaultForNewTenants)
   ON target.PlanId = source.PlanId
WHEN MATCHED THEN UPDATE SET Code = source.Code, SortOrder = source.SortOrder, IsPublic = source.IsPublic,
                             IsRecommended = source.IsRecommended, IsDefaultForNewTenants = source.IsDefaultForNewTenants
WHEN NOT MATCHED THEN INSERT (PlanId, Code, SortOrder, IsPublic, IsRecommended, IsDefaultForNewTenants)
     VALUES (source.PlanId, source.Code, source.SortOrder, source.IsPublic, source.IsRecommended, source.IsDefaultForNewTenants);

MERGE dbo.KB_SubscriptionFeatures AS target
USING (VALUES
    -- FeatureKey,                  ValueType, SortOrder, IsVisibleOnPricing
    ('MaximumStaff',                'Limit',    10, 1),
    ('MonthlyAppointments',         'Limit',    20, 1),
    ('MaximumLocations',            'Limit',    30, 1),
    ('MaximumBookableResources',    'Limit',    40, 1),
    ('PublicOnlineBooking',         'Boolean',  50, 1),
    ('AllIndustryTemplates',        'Boolean',  60, 1),
    ('PrepaidSmsReminders',         'Boolean',  70, 1),
    ('AllDiaryViews',               'Boolean',  80, 1),
    ('RecurringAppointments',       'Boolean',  90, 1),
    ('GroupBookings',               'Boolean', 100, 1),
    ('ResourceScheduling',          'Boolean', 110, 1),
    ('EmailReminders',              'Boolean', 120, 1),
    ('StripeCustomerPayments',      'Boolean', 130, 1),
    ('Deposits',                    'Boolean', 140, 1),
    ('WaitingLists',                'Boolean', 150, 1),
    ('SessionPackages',             'Boolean', 160, 1),
    ('StandardReports',             'Boolean', 170, 1),
    ('MultipleLocations',           'Boolean', 180, 1),
    ('AdvancedReports',             'Boolean', 190, 1),
    ('AdvancedPermissions',         'Boolean', 200, 1),
    ('CustomBranding',              'Boolean', 210, 1),
    ('AdvancedResourceManagement',  'Boolean', 220, 1),
    ('ApiAccess',                   'Boolean', 230, 1),
    ('PrioritySupport',             'Boolean', 240, 1)
) AS source (FeatureKey, ValueType, SortOrder, IsVisibleOnPricing)
   ON target.FeatureKey = source.FeatureKey
WHEN MATCHED THEN UPDATE SET ValueType = source.ValueType, SortOrder = source.SortOrder, IsVisibleOnPricing = source.IsVisibleOnPricing
WHEN NOT MATCHED THEN INSERT (FeatureKey, ValueType, SortOrder, IsVisibleOnPricing)
     VALUES (source.FeatureKey, source.ValueType, source.SortOrder, source.IsVisibleOnPricing);

-- Booleans: 1 = included. Limits: a number, or NULL = unlimited.
MERGE dbo.KB_SubscriptionPlanFeatures AS target
USING (
    SELECT PlanId, FeatureKey, BoolValue, LimitValue
      FROM (VALUES
        -- FeatureKey,                 Free bool/limit,  Standard,     Professional
        ('MaximumStaff',               NULL, 1,          NULL, 5,      NULL, NULL),
        ('MonthlyAppointments',        NULL, 50,         NULL, NULL,   NULL, NULL),
        ('MaximumLocations',           NULL, 1,          NULL, 1,      NULL, NULL),
        ('MaximumBookableResources',   NULL, 1,          NULL, NULL,   NULL, NULL),
        ('PublicOnlineBooking',        1,    NULL,       1,    NULL,   1,    NULL),
        ('AllIndustryTemplates',       1,    NULL,       1,    NULL,   1,    NULL),
        ('PrepaidSmsReminders',        1,    NULL,       1,    NULL,   1,    NULL),
        ('AllDiaryViews',              0,    NULL,       1,    NULL,   1,    NULL),
        ('RecurringAppointments',      0,    NULL,       1,    NULL,   1,    NULL),
        ('GroupBookings',              0,    NULL,       1,    NULL,   1,    NULL),
        ('ResourceScheduling',         0,    NULL,       1,    NULL,   1,    NULL),
        ('EmailReminders',             0,    NULL,       1,    NULL,   1,    NULL),
        ('StripeCustomerPayments',     0,    NULL,       1,    NULL,   1,    NULL),
        ('Deposits',                   0,    NULL,       1,    NULL,   1,    NULL),
        ('WaitingLists',               0,    NULL,       1,    NULL,   1,    NULL),
        ('SessionPackages',            0,    NULL,       1,    NULL,   1,    NULL),
        ('StandardReports',            0,    NULL,       1,    NULL,   1,    NULL),
        ('MultipleLocations',          0,    NULL,       0,    NULL,   1,    NULL),
        ('AdvancedReports',            0,    NULL,       0,    NULL,   1,    NULL),
        ('AdvancedPermissions',        0,    NULL,       0,    NULL,   1,    NULL),
        ('CustomBranding',             0,    NULL,       0,    NULL,   1,    NULL),
        ('AdvancedResourceManagement', 0,    NULL,       0,    NULL,   1,    NULL),
        ('ApiAccess',                  0,    NULL,       0,    NULL,   1,    NULL),
        ('PrioritySupport',            0,    NULL,       0,    NULL,   1,    NULL)
      ) AS v (FeatureKey, FreeBool, FreeLimit, StandardBool, StandardLimit, ProfessionalBool, ProfessionalLimit)
     CROSS APPLY (VALUES (CAST(1 AS SMALLINT), v.FreeBool, v.FreeLimit),
                         (CAST(2 AS SMALLINT), v.StandardBool, v.StandardLimit),
                         (CAST(3 AS SMALLINT), v.ProfessionalBool, v.ProfessionalLimit)) AS p (PlanId, BoolValue, LimitValue)
) AS source
   ON target.PlanId = source.PlanId AND target.FeatureKey = source.FeatureKey
WHEN MATCHED THEN UPDATE SET BoolValue = source.BoolValue, LimitValue = source.LimitValue
WHEN NOT MATCHED THEN INSERT (PlanId, FeatureKey, BoolValue, LimitValue) VALUES (source.PlanId, source.FeatureKey, source.BoolValue, source.LimitValue);

-- Proposed GBP launch prices (spec §21). Added only when the plan has no active price for that currency and
-- interval: later price changes keep the old row as a legacy price for existing subscribers (PRICING §1) and are
-- made with the Stripe price ids in Phase 10. EUR prices are added once set in Stripe (open question P1).
INSERT dbo.KB_SubscriptionPlanPrices (PlanId, CurrencyCode, BillingInterval, Amount)
SELECT s.PlanId, s.CurrencyCode, s.BillingInterval, s.Amount
  FROM (VALUES
    (CAST(1 AS SMALLINT), 'GBP', 'Month',   0.00),
    (CAST(1 AS SMALLINT), 'GBP', 'Year',    0.00),
    (CAST(2 AS SMALLINT), 'GBP', 'Month',   5.99),
    (CAST(2 AS SMALLINT), 'GBP', 'Year',   59.99),
    (CAST(3 AS SMALLINT), 'GBP', 'Month',  12.99),
    (CAST(3 AS SMALLINT), 'GBP', 'Year',  129.99)
  ) AS s (PlanId, CurrencyCode, BillingInterval, Amount)
 WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_SubscriptionPlanPrices AS p
                    WHERE p.PlanId = s.PlanId AND p.CurrencyCode = s.CurrencyCode AND p.BillingInterval = s.BillingInterval AND p.IsActive = 1);
