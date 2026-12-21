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
    ('Category.FittingsPersonal.Name',          'fr-FR', N'Essayages et rendez-vous personnels'),
    ('Category.SalonTreatment.Description', 'en-GB', N'Hair, beauty, nails, massage and grooming: a diary per stylist, several treatments in one visit and time to clean up between clients.'),
    ('Category.SalonTreatment.Description', 'fr-FR', N'Coiffure, esthétique, ongles, massage et toilettage : un agenda par collaborateur, plusieurs soins par visite et du temps de rangement entre deux clients.'),
    ('Category.HealthcareClinical.Description', 'en-GB', N'Clinics and practices: appointments with the right practitioner in a free treatment room, follow-ups and discreet reminders. Not a clinical records system.'),
    ('Category.HealthcareClinical.Description', 'fr-FR', N'Cabinets et cliniques : rendez-vous avec le bon praticien dans une salle libre, suivis et rappels discrets. Ce n''est pas un dossier médical.'),
    ('Category.TherapyCounselling.Description', 'en-GB', N'Weekly sessions with the same therapist, in person or online, with packages and reminders that never reveal what the appointment is for.'),
    ('Category.TherapyCounselling.Description', 'fr-FR', N'Séances hebdomadaires avec le même thérapeute, en cabinet ou en ligne, avec forfaits et rappels qui ne dévoilent jamais l''objet du rendez-vous.'),
    ('Category.PersonalTrainingCoaching.Description', 'en-GB', N'One-to-one and small group sessions, at your venue or your client''s, with packages and repeat bookings.'),
    ('Category.PersonalTrainingCoaching.Description', 'fr-FR', N'Séances individuelles ou en petit groupe, chez vous ou chez le client, avec forfaits et réservations récurrentes.'),
    ('Category.ClassesGroupSessions.Description', 'en-GB', N'A timetable of classes with places, waiting lists, class passes and attendance registers.'),
    ('Category.ClassesGroupSessions.Description', 'fr-FR', N'Un planning de cours avec places limitées, listes d''attente, cartes de cours et feuilles de présence.'),
    ('Category.EducationLessons.Description', 'en-GB', N'Lessons for students of every age, booked by term, with pick-up points and lesson packages.'),
    ('Category.EducationLessons.Description', 'fr-FR', N'Cours pour élèves de tous âges, réservés par trimestre, avec points de rendez-vous et forfaits.'),
    ('Category.ProfessionalConsultations.Description', 'en-GB', N'Client meetings in the office, by video or by phone, with follow-ups and confidential details kept private.'),
    ('Category.ProfessionalConsultations.Description', 'fr-FR', N'Rendez-vous clients au bureau, en visio ou par téléphone, avec suivis et informations confidentielles protégées.'),
    ('Category.MobileOnsite.Description', 'en-GB', N'Jobs at the customer''s address, with travel time, service areas by postcode and job stages from on the way to done.'),
    ('Category.MobileOnsite.Description', 'fr-FR', N'Interventions à l''adresse du client, avec temps de trajet, zones desservies par code postal et étapes de l''intervention.'),
    ('Category.WorkshopRepairs.Description', 'en-GB', N'A diary per bay or bench, jobs of any length, stages such as awaiting parts, and collection appointments.'),
    ('Category.WorkshopRepairs.Description', 'fr-FR', N'Un agenda par poste ou établi, des interventions de toute durée, des étapes comme l''attente de pièces et des rendez-vous de retrait.'),
    ('Category.PropertyViewings.Description', 'en-GB', N'Viewings, valuations and surveys at the property, with travel time and group viewings.'),
    ('Category.PropertyViewings.Description', 'fr-FR', N'Visites, estimations et expertises sur place, avec temps de trajet et visites groupées.'),
    ('Category.StudioCreative.Description', 'en-GB', N'Studios and equipment booked by the hour, with or without an engineer or photographer, and turnaround time between sessions.'),
    ('Category.StudioCreative.Description', 'fr-FR', N'Studios et matériel réservés à l''heure, avec ou sans ingénieur ou photographe, et un temps de remise en état entre deux séances.'),
    ('Category.FittingsPersonal.Description', 'en-GB', N'Consultations, fittings and collections with the same consultant, a fitting room when you need one and notes on each client''s preferences.'),
    ('Category.FittingsPersonal.Description', 'fr-FR', N'Consultations, essayages et retraits avec le même conseiller, un salon d''essayage si besoin et des notes sur les préférences de chaque client.')
) AS source (TextKey, Culture, TextValue)
   ON target.ScopeCode = 'Platform' AND target.ScopeId = 0 AND target.TextKey = source.TextKey AND target.Culture = source.Culture
WHEN MATCHED THEN UPDATE SET TextValue = source.TextValue
WHEN NOT MATCHED THEN INSERT (ScopeCode, ScopeId, TextKey, Culture, TextValue) VALUES ('Platform', 0, source.TextKey, source.Culture, source.TextValue);
