using Booker.Application.Management;
using Booker.Infrastructure.Data;

namespace Booker.Infrastructure.Repositories;

public sealed class OnboardingRepository(IDatabaseExecutor db) : IOnboardingRepository
{
    public Task<OnboardingState?> GetAsync(int tenantId, CancellationToken cancellationToken = default) =>
        db.QuerySingleAsync(KbProcedures.Onboarding.Get,
            r => new OnboardingState(
                r.GetByte("OnboardingStep"), r.GetNullableInt16("IndustryId"), r.GetNullableInt32("TemplateVersionId"),
                r.GetInt32("LocationCount"), r.GetInt32("StaffCount"), r.GetInt32("ServiceCount"), r.GetInt32("ResourceCount")),
            new ParameterBuilder().Int("@TenantId", tenantId), cancellationToken);

    public Task SetStepAsync(Actor actor, int onboardingStep, CancellationToken cancellationToken = default) =>
        db.ExecuteNonQueryAsync(KbProcedures.Onboarding.SetStep,
            ManagementMapping.Actor(actor).TinyInt("@Step", checked((byte)onboardingStep)), cancellationToken);
}
