-- Platform default notification wording (Phase 12, spec §27–§30), in English and French. Businesses may override
-- the SMS wording; the emails to the business are platform wording. Only missing rows are added, so wording edited
-- later (Phase 13 admin) is kept. Tokens: {BusinessName}, {Date}, {Time}, {StaffFirstName}, {CustomerFirstName} in
-- SMS; {BusinessName}, {Credits}, {Amount}, {Link} in email. French SMS stay within two UCS-2 segments.
MERGE dbo.KB_NotificationTemplates AS target
USING (VALUES
    ('Confirmation', 'Sms', 'en-GB', NULL, N'{BusinessName}: your appointment on {Date} at {Time} is confirmed.'),
    ('Reminder',     'Sms', 'en-GB', NULL, N'Reminder from {BusinessName}: your appointment is on {Date} at {Time}. See you soon.'),
    ('Cancellation', 'Sms', 'en-GB', NULL, N'{BusinessName}: your appointment on {Date} at {Time} has been cancelled.'),
    ('Reschedule',   'Sms', 'en-GB', NULL, N'{BusinessName}: your appointment has moved to {Date} at {Time}.'),
    ('Confirmation', 'Sms', 'fr-FR', NULL, N'{BusinessName} : votre rendez-vous du {Date} à {Time} est confirmé.'),
    ('Reminder',     'Sms', 'fr-FR', NULL, N'Rappel de {BusinessName} : votre rendez-vous est le {Date} à {Time}. À bientôt !'),
    ('Cancellation', 'Sms', 'fr-FR', NULL, N'{BusinessName} : votre rendez-vous du {Date} à {Time} a été annulé.'),
    ('Reschedule',   'Sms', 'fr-FR', NULL, N'{BusinessName} : votre rendez-vous a été déplacé au {Date} à {Time}.'),
    ('LowBalance', 'Email', 'en-GB', N'Your SMS balance is running low',
        N'Your SMS balance is running low. You have {Credits} credits remaining.

Buy credits: {Link}'),
    ('LowBalance', 'Email', 'fr-FR', N'Votre solde SMS est bas',
        N'Votre solde SMS est bas. Il vous reste {Credits} crédits.

Acheter des crédits : {Link}'),
    ('SmsNotSent', 'Email', 'en-GB', N'Some SMS messages could not be sent',
        N'{BusinessName} has too few SMS credits, so some messages to customers were not sent. Messages whose time has passed will not be sent later.

Buy credits: {Link}'),
    ('SmsNotSent', 'Email', 'fr-FR', N'Certains SMS n''ont pas pu être envoyés',
        N'{BusinessName} n''a plus assez de crédits SMS : certains messages aux clients n''ont pas été envoyés. Les messages dont l''heure est passée ne seront pas envoyés plus tard.

Acheter des crédits : {Link}'),
    ('AutoTopUpSucceeded', 'Email', 'en-GB', N'Automatic SMS top-up: {Credits} credits added',
        N'We added {Credits} SMS credits to {BusinessName} for {Amount}, as set in your automatic top-up.

Your SMS credits: {Link}'),
    ('AutoTopUpSucceeded', 'Email', 'fr-FR', N'Recharge SMS automatique : {Credits} crédits ajoutés',
        N'Nous avons ajouté {Credits} crédits SMS à {BusinessName} pour {Amount}, selon votre recharge automatique.

Vos crédits SMS : {Link}'),
    ('AutoTopUpFailed', 'Email', 'en-GB', N'Automatic SMS top-up failed',
        N'We could not take payment for an automatic SMS top-up for {BusinessName}, so automatic top-up is paused. Check your card and switch it back on:

{Link}'),
    ('AutoTopUpFailed', 'Email', 'fr-FR', N'Échec de la recharge SMS automatique',
        N'Le paiement d''une recharge SMS automatique pour {BusinessName} n''a pas abouti : la recharge automatique est suspendue. Vérifiez votre carte et réactivez-la :

{Link}')
) AS source (Kind, Channel, Culture, Subject, Body)
   ON target.TenantId IS NULL AND target.Kind = source.Kind AND target.Channel = source.Channel AND target.Culture = source.Culture
WHEN NOT MATCHED THEN INSERT (TenantId, Kind, Channel, Culture, Subject, Body)
     VALUES (NULL, source.Kind, source.Channel, source.Culture, source.Subject, source.Body);
