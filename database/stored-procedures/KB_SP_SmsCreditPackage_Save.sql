CREATE OR ALTER PROCEDURE dbo.KB_SP_SmsCreditPackage_Save
    @Code           VARCHAR (30),
    @Credits        INT,
    @SortOrder      SMALLINT,
    @IsVisible      BIT,
    @IsAvailable    BIT,
    @IsRecommended  BIT,
    @ActorUserId    BIGINT
AS
/*  Purpose : Creates or changes an SMS credit package (spec §25: quantities, visibility, recommended package and
              availability are configured by the administrators). At most one package is recommended. Past purchases
              keep the credits they were sold with. Audited with the before and after values.
    Tenancy : Platform (administrators only).
    Errors  : 50400 Admin.PackageInvalid.
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Code IS NULL OR @Code NOT LIKE '[a-z0-9]%' OR @Code LIKE '%[^a-z0-9-]%' OR LEN(@Code) > 30 OR @Credits IS NULL OR @Credits < 1 OR @Credits > 1000000
        THROW 50400, N'Admin.PackageInvalid', 1;

    BEGIN TRAN;
    DECLARE @Before NVARCHAR (300) = (SELECT Credits AS credits, SortOrder AS sortOrder, IsVisible AS isVisible, IsAvailable AS isAvailable,
                                             IsRecommended AS isRecommended
                                        FROM dbo.KB_SmsCreditPackages WITH (UPDLOCK, HOLDLOCK) WHERE Code = @Code
                                         FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    IF @IsRecommended = 1
        UPDATE dbo.KB_SmsCreditPackages SET IsRecommended = 0 WHERE Code <> @Code AND IsRecommended = 1;

    IF @Before IS NULL
        INSERT dbo.KB_SmsCreditPackages (Code, Credits, SortOrder, IsVisible, IsAvailable, IsRecommended)
        VALUES (@Code, @Credits, @SortOrder, @IsVisible, @IsAvailable, @IsRecommended);
    ELSE
        UPDATE dbo.KB_SmsCreditPackages
           SET Credits = @Credits, SortOrder = @SortOrder, IsVisible = @IsVisible, IsAvailable = @IsAvailable, IsRecommended = @IsRecommended
         WHERE Code = @Code;

    INSERT dbo.KB_AuditLogs (TenantId, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson)
    VALUES (NULL, @ActorUserId, 'PlatformAdmin', CASE WHEN @Before IS NULL THEN 'SmsPackage.Created' ELSE 'SmsPackage.Updated' END,
            'SmsCreditPackage', @Code,
            (SELECT JSON_QUERY(@Before) AS [before], @Credits AS [after.credits], @SortOrder AS [after.sortOrder], @IsVisible AS [after.isVisible],
                    @IsAvailable AS [after.isAvailable], @IsRecommended AS [after.isRecommended]
               FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));
    COMMIT;
END
