-- Records one applied script. Parameters: @ScriptName, @ScriptKind, @Checksum. Runs in the script's transaction.
MERGE dbo.KB_SchemaVersions AS target
USING (SELECT @ScriptName AS ScriptName, @ScriptKind AS ScriptKind, @Checksum AS Checksum) AS source
   ON target.ScriptName = source.ScriptName
WHEN MATCHED THEN
    UPDATE SET Checksum = source.Checksum, ScriptKind = source.ScriptKind,
               LastAppliedUtc = SYSUTCDATETIME(), AppliedCount = target.AppliedCount + 1, AppliedBy = SUSER_SNAME()
WHEN NOT MATCHED THEN
    INSERT (ScriptName, ScriptKind, Checksum) VALUES (source.ScriptName, source.ScriptKind, source.Checksum);
