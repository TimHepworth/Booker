CREATE OR ALTER PROCEDURE dbo.KB_SP_Capability_List
AS
/*  Purpose : The capability catalogue and the subscription features each capability needs.
    Tenancy : Platform (read-only reference data).
    Result  : 1 capabilities; 2 feature requirements.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT CapabilityId, Code, ParameterSchemaVersion, IsActive FROM dbo.KB_Capabilities ORDER BY CapabilityId;

    SELECT c.Code AS CapabilityCode, r.FeatureKey
      FROM dbo.KB_CapabilityFeatureRequirements AS r
      JOIN dbo.KB_Capabilities AS c ON c.CapabilityId = r.CapabilityId
     ORDER BY c.CapabilityId, r.FeatureKey;
END
