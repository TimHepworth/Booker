-- Reference data: industries and their names. An industry becomes selectable once a published template
-- lists it (KB_SP_TemplateVersion_Publish sets DefaultTemplateId). Phase 7 adds the other categories. Idempotent.
MERGE dbo.KB_Industries AS target
USING (VALUES
    (101, 'Hairdressers', 1, 10),
    (102, 'Barbers', 1, 20),
    (103, 'NailSalons', 1, 30),
    (104, 'BeautyTherapists', 1, 40),
    (105, 'MassageTherapists', 1, 50),
    (106, 'TattooStudios', 1, 60),
    (107, 'DogGroomers', 1, 70),
    (108, 'AestheticClinics', 1, 80),
    (601, 'DrivingInstructors', 6, 10),
    (602, 'PrivateTutors', 6, 20),
    (603, 'MusicTeachers', 6, 30),
    (604, 'LanguageTutors', 6, 40),
    (605, 'ComputerTutors', 6, 50)
) AS source (IndustryId, Code, BusinessCategoryId, SortOrder)
   ON target.IndustryId = source.IndustryId
WHEN MATCHED THEN UPDATE SET Code = source.Code, BusinessCategoryId = source.BusinessCategoryId, SortOrder = source.SortOrder
WHEN NOT MATCHED THEN INSERT (IndustryId, Code, BusinessCategoryId, SortOrder) VALUES (source.IndustryId, source.Code, source.BusinessCategoryId, source.SortOrder);

MERGE dbo.KB_Translations AS target
USING (VALUES
    ('Industry.Hairdressers.Name', 'en-GB', N'Hairdressers'),
    ('Industry.Hairdressers.Name', 'fr-FR', N'Coiffeurs'),
    ('Industry.Barbers.Name', 'en-GB', N'Barbers'),
    ('Industry.Barbers.Name', 'fr-FR', N'Barbiers'),
    ('Industry.NailSalons.Name', 'en-GB', N'Nail salons'),
    ('Industry.NailSalons.Name', 'fr-FR', N'Onglerie'),
    ('Industry.BeautyTherapists.Name', 'en-GB', N'Beauty therapists'),
    ('Industry.BeautyTherapists.Name', 'fr-FR', N'Esthéticiennes'),
    ('Industry.MassageTherapists.Name', 'en-GB', N'Massage therapists'),
    ('Industry.MassageTherapists.Name', 'fr-FR', N'Masseurs'),
    ('Industry.TattooStudios.Name', 'en-GB', N'Tattoo studios'),
    ('Industry.TattooStudios.Name', 'fr-FR', N'Salons de tatouage'),
    ('Industry.DogGroomers.Name', 'en-GB', N'Dog groomers'),
    ('Industry.DogGroomers.Name', 'fr-FR', N'Toiletteurs pour chiens'),
    ('Industry.AestheticClinics.Name', 'en-GB', N'Aesthetic clinics'),
    ('Industry.AestheticClinics.Name', 'fr-FR', N'Cliniques esthétiques'),
    ('Industry.DrivingInstructors.Name', 'en-GB', N'Driving instructors'),
    ('Industry.DrivingInstructors.Name', 'fr-FR', N'Moniteurs d''auto-école'),
    ('Industry.PrivateTutors.Name', 'en-GB', N'Private tutors'),
    ('Industry.PrivateTutors.Name', 'fr-FR', N'Professeurs particuliers'),
    ('Industry.MusicTeachers.Name', 'en-GB', N'Music teachers'),
    ('Industry.MusicTeachers.Name', 'fr-FR', N'Professeurs de musique'),
    ('Industry.LanguageTutors.Name', 'en-GB', N'Language tutors'),
    ('Industry.LanguageTutors.Name', 'fr-FR', N'Professeurs de langues'),
    ('Industry.ComputerTutors.Name', 'en-GB', N'Computer tutors'),
    ('Industry.ComputerTutors.Name', 'fr-FR', N'Formateurs en informatique')
) AS source (TextKey, Culture, TextValue)
   ON target.ScopeCode = 'Platform' AND target.ScopeId = 0 AND target.TextKey = source.TextKey AND target.Culture = source.Culture
WHEN MATCHED THEN UPDATE SET TextValue = source.TextValue
WHEN NOT MATCHED THEN INSERT (ScopeCode, ScopeId, TextKey, Culture, TextValue) VALUES ('Platform', 0, source.TextKey, source.Culture, source.TextValue);
