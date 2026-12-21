CREATE OR ALTER PROCEDURE dbo.KB_SP_Onboarding_SetStep
    @TenantId     INT,
    @ActorUserId  BIGINT,
    @Step         TINYINT
AS
/*  Purpose : Record the onboarding step to resume at. Never moves backwards.
    Tenancy : Tenant-scoped. Needs Business.Manage.
    Errors  : 50400 OnboardingStepInvalid; 50403.
*/
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.KB_FN_MemberHasPermission(@TenantId, @ActorUserId, 'Business.Manage'))
        THROW 50403, N'Not allowed.', 1;

    IF @Step NOT BETWEEN 1 AND 10
        THROW 50400, N'OnboardingStepInvalid', 1;

    UPDATE dbo.KB_Tenants SET OnboardingStep = @Step, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
     WHERE TenantId = @TenantId AND OnboardingStep < @Step;
END
