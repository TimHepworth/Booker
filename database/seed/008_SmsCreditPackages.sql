-- Reference data: SMS credit packages and their GBP list prices (spec §25, SMS.md §2). Illustrative retail prices,
-- to be checked against provider costs before launch; administrators change them as data (Phase 13). Stripe price
-- ids come from configuration (Sms:Prices), not from here. Idempotent: existing prices are left as they are.
MERGE dbo.KB_SmsCreditPackages AS target
USING (VALUES
    -- Code,      Credits, SortOrder, IsRecommended
    ('Sms50',     50,      10,        0),
    ('Sms100',    100,     20,        0),
    ('Sms250',    250,     30,        1),
    ('Sms500',    500,     40,        0),
    ('Sms1000',   1000,    50,        0),
    ('Sms2500',   2500,    60,        0)
) AS source (Code, Credits, SortOrder, IsRecommended)
   ON target.Code = source.Code
WHEN MATCHED THEN UPDATE SET Credits = source.Credits, SortOrder = source.SortOrder, IsRecommended = source.IsRecommended
WHEN NOT MATCHED THEN INSERT (Code, Credits, SortOrder, IsRecommended) VALUES (source.Code, source.Credits, source.SortOrder, source.IsRecommended);

INSERT dbo.KB_SmsCreditPackagePrices (SmsCreditPackageId, CurrencyCode, Amount)
SELECT p.SmsCreditPackageId, 'GBP', v.Amount
  FROM (VALUES ('Sms50', 3.00), ('Sms100', 5.50), ('Sms250', 12.50), ('Sms500', 22.50), ('Sms1000', 40.00), ('Sms2500', 87.50)) AS v (Code, Amount)
  JOIN dbo.KB_SmsCreditPackages AS p ON p.Code = v.Code
 WHERE NOT EXISTS (SELECT 1 FROM dbo.KB_SmsCreditPackagePrices AS x WHERE x.SmsCreditPackageId = p.SmsCreditPackageId AND x.CurrencyCode = 'GBP' AND x.IsActive = 1);
