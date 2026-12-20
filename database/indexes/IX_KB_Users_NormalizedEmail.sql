CREATE UNIQUE INDEX IX_KB_Users_NormalizedEmail ON dbo.KB_Users (NormalizedEmail) WHERE NormalizedEmail IS NOT NULL;
