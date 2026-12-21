/*
0007: Public online booking (Phase 8). A customer booking online can add the person, pet, vehicle or property the
booking is for, so a service recipient no longer always has a member who created it: CreatedByUserId becomes
nullable (NULL = created by the customer through the public booking page). See docs/DATABASE.md §4.9.
Recovery: the column can be made NOT NULL again only after every NULL has been given a user id.
*/

ALTER TABLE dbo.KB_ServiceRecipients ALTER COLUMN CreatedByUserId BIGINT NULL;
GO
