-- Application runtime role. Members may only EXECUTE KB_SP_ procedures
-- (granted in Script.PostDeployment.sql). No table permissions are granted.
CREATE ROLE kb_app_executor AUTHORIZATION dbo;
