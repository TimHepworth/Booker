-- Reference data: the 12 business categories (spec §12) and their names. Idempotent.
MERGE dbo.KB_BusinessCategories AS target
USING (VALUES
    (1,  'SalonTreatment',            10),
    (2,  'HealthcareClinical',        20),
    (3,  'TherapyCounselling',        30),
    (4,  'PersonalTrainingCoaching',  40),
    (5,  'ClassesGroupSessions',      50),
    (6,  'EducationLessons',          60),
    (7,  'ProfessionalConsultations', 70),
    (8,  'MobileOnsite',              80),
    (9,  'WorkshopRepairs',           90),
    (10, 'PropertyViewings',          100),
    (11, 'StudioCreative',            110),
    (12, 'FittingsPersonal',          120)
) AS source (BusinessCategoryId, Code, SortOrder)
   ON target.BusinessCategoryId = source.BusinessCategoryId
WHEN MATCHED THEN UPDATE SET Code = source.Code, SortOrder = source.SortOrder
WHEN NOT MATCHED THEN INSERT (BusinessCategoryId, Code, SortOrder) VALUES (source.BusinessCategoryId, source.Code, source.SortOrder);

MERGE dbo.KB_Translations AS target
USING (VALUES
    ('Category.SalonTreatment.Name',            'en-GB', N'Salon and treatment'),
    ('Category.SalonTreatment.Name',            'fr-FR', N'Salons et soins'),
    ('Category.HealthcareClinical.Name',        'en-GB', N'Healthcare and clinical'),
    ('Category.HealthcareClinical.Name',        'fr-FR', N'Santé et cliniques'),
    ('Category.TherapyCounselling.Name',        'en-GB', N'Therapy and counselling'),
    ('Category.TherapyCounselling.Name',        'fr-FR', N'Thérapie et accompagnement'),
    ('Category.PersonalTrainingCoaching.Name',  'en-GB', N'Personal training and coaching'),
    ('Category.PersonalTrainingCoaching.Name',  'fr-FR', N'Coaching sportif et personnel'),
    ('Category.ClassesGroupSessions.Name',      'en-GB', N'Classes and group sessions'),
    ('Category.ClassesGroupSessions.Name',      'fr-FR', N'Cours collectifs'),
    ('Category.EducationLessons.Name',          'en-GB', N'Education and lessons'),
    ('Category.EducationLessons.Name',          'fr-FR', N'Enseignement et cours'),
    ('Category.ProfessionalConsultations.Name', 'en-GB', N'Professional consultations'),
    ('Category.ProfessionalConsultations.Name', 'fr-FR', N'Conseil et services professionnels'),
    ('Category.MobileOnsite.Name',              'en-GB', N'Mobile and on-site services'),
    ('Category.MobileOnsite.Name',              'fr-FR', N'Services à domicile et sur site'),
    ('Category.WorkshopRepairs.Name',           'en-GB', N'Workshop and repairs'),
    ('Category.WorkshopRepairs.Name',           'fr-FR', N'Ateliers et réparations'),
    ('Category.PropertyViewings.Name',          'en-GB', N'Property and viewings'),
    ('Category.PropertyViewings.Name',          'fr-FR', N'Immobilier et visites'),
    ('Category.StudioCreative.Name',            'en-GB', N'Studio and creative sessions'),
    ('Category.StudioCreative.Name',            'fr-FR', N'Studios et séances créatives'),
    ('Category.FittingsPersonal.Name',          'en-GB', N'Fittings and personal appointments'),
    ('Category.FittingsPersonal.Name',          'fr-FR', N'Essayages et rendez-vous personnels')
) AS source (TextKey, Culture, TextValue)
   ON target.ScopeCode = 'Platform' AND target.ScopeId = 0 AND target.TextKey = source.TextKey AND target.Culture = source.Culture
WHEN MATCHED THEN UPDATE SET TextValue = source.TextValue
WHEN NOT MATCHED THEN INSERT (ScopeCode, ScopeId, TextKey, Culture, TextValue) VALUES ('Platform', 0, source.TextKey, source.Culture, source.TextValue);
