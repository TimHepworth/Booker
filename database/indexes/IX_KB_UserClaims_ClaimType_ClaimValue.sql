CREATE INDEX IX_KB_UserClaims_ClaimType_ClaimValue ON dbo.KB_UserClaims (ClaimType) INCLUDE (ClaimValue, UserId);
