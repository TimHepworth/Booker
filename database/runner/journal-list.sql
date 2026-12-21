-- Lists the scripts already applied, for the migrator to compare with the files.
SELECT ScriptName, ScriptKind, Checksum FROM dbo.KB_SchemaVersions;
