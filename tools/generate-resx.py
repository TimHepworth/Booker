"""Generates SharedResource.resx (en-GB, neutral) and SharedResource.fr.resx from one table.

Keeping both languages side by side makes missing translations obvious. Run from the repo root:
    python3 tools/generate-resx.py
A unit test also checks that both .resx files contain exactly the same keys.
"""
from xml.sax.saxutils import escape
import pathlib

S = {
# key: (English (UK), French (France))
"Common.SkipToContent": ("Skip to main content", "Aller au contenu principal"),
"Common.Close": ("Close", "Fermer"),
"Common.Save": ("Save changes", "Enregistrer"),
"Common.Send": ("Send", "Envoyer"),
"Common.BackHome": ("Back to the home page", "Retour à l’accueil"),

"Nav.Main": ("Main navigation", "Navigation principale"),
"Nav.Toggle": ("Open menu", "Ouvrir le menu"),
"Nav.Login": ("Log in", "Se connecter"),
"Nav.Logout": ("Log out", "Se déconnecter"),
"Nav.StartFree": ("Start free", "Commencer gratuitement"),
"Nav.OpenApp": ("Open KeyBooker", "Ouvrir KeyBooker"),
"Nav.Privacy": ("Privacy", "Confidentialité"),
"Nav.Terms": ("Terms", "Conditions"),
"Nav.Dashboard": ("Dashboard", "Tableau de bord"),
"Nav.Settings": ("Settings", "Paramètres"),
"Nav.Businesses": ("Businesses", "Établissements"),
"Nav.Account": ("Your account", "Votre compte"),
"Nav.AccountSecurity": ("Account security", "Sécurité du compte"),
"Nav.ComingSoonNote": ("Diary, customers, staff and services arrive in the next releases.", "L’agenda, les clients, le personnel et les prestations arrivent dans les prochaines versions."),

"Language.Label": ("Language", "Langue"),
"Theme.Label": ("Theme", "Thème"),
"Theme.Light": ("Light", "Clair"),
"Theme.Dark": ("Dark", "Sombre"),
"Theme.System": ("System", "Système"),
"Js.Theme.SaveFailed": ("Your theme couldn’t be saved to your account. It will still apply on this device.", "Votre thème n’a pas pu être enregistré dans votre compte. Il reste appliqué sur cet appareil."),

"Home.Title": ("Simple, affordable appointment booking", "Prise de rendez-vous simple et abordable"),
"Home.Eyebrow": ("Appointment booking for every kind of business", "La prise de rendez-vous pour tous les métiers"),
"Home.Headline": ("Start taking bookings for free.", "Commencez à prendre des rendez-vous gratuitement."),
"Home.Lead": ("Simple, affordable appointment booking with a diary that fits your industry. Only pay for the SMS reminders you need.", "Une prise de rendez-vous simple et abordable, avec un agenda adapté à votre métier. Ne payez que les rappels SMS dont vous avez besoin."),
"Home.Cta": ("Create your free account", "Créer votre compte gratuit"),
"Home.NoCard": ("No credit card required.", "Aucune carte bancaire requise."),
"Home.Feature.Diary": ("A diary designed for your industry", "Un agenda pensé pour votre métier"),
"Home.Feature.Online": ("Online booking for your customers", "La réservation en ligne pour vos clients"),
"Home.Feature.Sms": ("Prepaid SMS reminders on every plan", "Des rappels SMS prépayés avec toutes les formules"),
"Home.Feature.Languages": ("English and French, light and dark", "En anglais et en français, en mode clair ou sombre"),

"Privacy.Title": ("Privacy notice", "Politique de confidentialité"),
"Privacy.Intro": ("KeyBooker processes the personal data you give us to run your account and your business’s bookings.", "KeyBooker traite les données personnelles que vous nous confiez pour gérer votre compte et les réservations de votre établissement."),
"Privacy.Draft": ("The full legal text will be published before commercial launch.", "Le texte juridique complet sera publié avant le lancement commercial."),
"Terms.Title": ("Terms of service", "Conditions d’utilisation"),
"Terms.Intro": ("These terms govern your use of KeyBooker.", "Ces conditions régissent votre utilisation de KeyBooker."),

"Register.Title": ("Create your free account", "Créer votre compte gratuit"),
"Register.Subtitle": ("Set up your account and your business in one step.", "Créez votre compte et votre établissement en une seule étape."),
"Register.Section.You": ("About you", "Vous"),
"Register.Section.Business": ("Your business", "Votre établissement"),
"Register.PasswordHelp": ("At least 10 characters, with upper and lower case letters and a number.", "Au moins 10 caractères, avec des majuscules, des minuscules et un chiffre."),
"Register.CurrencyHelp": ("The currency you charge customers in. It doesn’t depend on your language.", "La devise dans laquelle vous facturez vos clients. Elle ne dépend pas de votre langue."),
"Register.Submit": ("Create account", "Créer mon compte"),
"Register.HaveAccount": ("Already have an account?", "Vous avez déjà un compte ?"),

"Login.Title": ("Log in to KeyBooker", "Connexion à KeyBooker"),
"Login.Submit": ("Log in", "Se connecter"),
"Login.Forgot": ("Forgotten your password?", "Mot de passe oublié ?"),
"Login.NoAccount": ("New to KeyBooker?", "Nouveau sur KeyBooker ?"),
"Login.ResendConfirmation": ("Resend the confirmation email", "Renvoyer l’e-mail de confirmation"),
"Account.Login.Invalid": ("That email and password don’t match an account.", "Cet e-mail et ce mot de passe ne correspondent à aucun compte."),
"Account.Login.NotConfirmed": ("Please confirm your email address first. Check your inbox for the link.", "Veuillez d’abord confirmer votre adresse e-mail. Le lien se trouve dans votre boîte de réception."),
"Account.Reset.InvalidLink": ("This reset link isn’t valid. Please request a new one.", "Ce lien de réinitialisation n’est pas valide. Veuillez en demander un nouveau."),
"Account.Security.PasswordChanged": ("Your password has been changed.", "Votre mot de passe a été modifié."),

"CheckEmail.Title": ("Check your email", "Consultez vos e-mails"),
"CheckEmail.Body": ("We’ve sent you a link to confirm your email address. Open it to finish setting up your account.", "Nous vous avons envoyé un lien pour confirmer votre adresse e-mail. Ouvrez-le pour terminer la création de votre compte."),
"ConfirmEmail.Title": ("Email confirmation", "Confirmation de l’e-mail"),
"ConfirmEmail.Success": ("Your email address is confirmed.", "Votre adresse e-mail est confirmée."),
"ConfirmEmail.Failed": ("This confirmation link isn’t valid or has expired.", "Ce lien de confirmation n’est pas valide ou a expiré."),
"Lockout.Title": ("Account temporarily locked", "Compte temporairement verrouillé"),
"Lockout.Body": ("Too many unsuccessful attempts. Please try again in 15 minutes, or reset your password.", "Trop de tentatives infructueuses. Réessayez dans 15 minutes ou réinitialisez votre mot de passe."),
"Forgot.Body": ("Enter your email address and we’ll send you a link to choose a new password.", "Saisissez votre adresse e-mail et nous vous enverrons un lien pour choisir un nouveau mot de passe."),
"Forgot.Sent": ("If an account exists for that address, we’ve sent a reset link.", "Si un compte existe pour cette adresse, nous avons envoyé un lien de réinitialisation."),
"Reset.Title": ("Choose a new password", "Choisir un nouveau mot de passe"),
"Reset.Submit": ("Save password", "Enregistrer le mot de passe"),
"Reset.Done": ("Your password has been reset.", "Votre mot de passe a été réinitialisé."),
"Security.ChangePassword": ("Change password", "Changer de mot de passe"),

"Email.Confirm.Subject": ("Confirm your KeyBooker account", "Confirmez votre compte KeyBooker"),
"Email.Confirm.Html": ("<p>Hello {0},</p><p>Please confirm your email address to finish setting up KeyBooker:</p><p><a href=\"{1}\">Confirm my email address</a></p>", "<p>Bonjour {0},</p><p>Veuillez confirmer votre adresse e-mail pour terminer la configuration de KeyBooker :</p><p><a href=\"{1}\">Confirmer mon adresse e-mail</a></p>"),
"Email.Confirm.Text": ("Hello {0},\n\nPlease confirm your email address to finish setting up KeyBooker:\n{1}", "Bonjour {0},\n\nVeuillez confirmer votre adresse e-mail pour terminer la configuration de KeyBooker :\n{1}"),
"Email.ResetPassword.Subject": ("Reset your KeyBooker password", "Réinitialisez votre mot de passe KeyBooker"),
"Email.ResetPassword.Html": ("<p>Someone asked to reset your KeyBooker password. If it was you, choose a new one here:</p><p><a href=\"{0}\">Reset my password</a></p><p>If it wasn’t you, you can ignore this email.</p>", "<p>Une réinitialisation de votre mot de passe KeyBooker a été demandée. Si c’est vous, choisissez-en un nouveau ici :</p><p><a href=\"{0}\">Réinitialiser mon mot de passe</a></p><p>Si ce n’est pas vous, ignorez cet e-mail.</p>"),
"Email.ResetPassword.Text": ("Someone asked to reset your KeyBooker password. If it was you, choose a new one here:\n{0}\n\nIf it wasn’t you, you can ignore this email.", "Une réinitialisation de votre mot de passe KeyBooker a été demandée. Si c’est vous, choisissez-en un nouveau ici :\n{0}\n\nSi ce n’est pas vous, ignorez cet e-mail."),

"Business.Switch": ("Switch business", "Changer d’établissement"),
"Business.NoneSelected": ("Choose a business", "Choisir un établissement"),
"Business.AddAnother": ("Add a business", "Ajouter un établissement"),
"Business.Create": ("Create business", "Créer l’établissement"),
"Business.Current": ("Current", "Actuel"),
"Business.Open": ("Open", "Ouvrir"),

"Dashboard.Welcome": ("Welcome, {0}", "Bienvenue, {0}"),
"Dashboard.Business": ("Your business", "Votre établissement"),
"Dashboard.Empty.Title": ("Your diary is on its way", "Votre agenda arrive bientôt"),
"Dashboard.Empty.Body": ("Appointments, staff and services will appear here as they’re added in upcoming releases.", "Les rendez-vous, le personnel et les prestations apparaîtront ici dans les prochaines versions."),

"Settings.Business": ("Business details", "Informations de l’établissement"),
"Settings.Saved": ("Business details saved.", "Informations de l’établissement enregistrées."),

"Field.YourName": ("Your name", "Votre nom"),
"Field.Email": ("Email address", "Adresse e-mail"),
"Field.Password": ("Password", "Mot de passe"),
"Field.ConfirmPassword": ("Confirm password", "Confirmer le mot de passe"),
"Field.CurrentPassword": ("Current password", "Mot de passe actuel"),
"Field.NewPassword": ("New password", "Nouveau mot de passe"),
"Field.RememberMe": ("Keep me signed in", "Rester connecté"),
"Field.BusinessName": ("Business name", "Nom de l’établissement"),
"Field.TimeZone": ("Time zone", "Fuseau horaire"),
"Field.Currency": ("Currency", "Devise"),
"Field.DefaultLanguage": ("Default language", "Langue par défaut"),
"Field.AcceptTerms": ("I agree to the terms of service and privacy notice", "J’accepte les conditions d’utilisation et la politique de confidentialité"),
"Field.YourRole": ("Your role", "Votre rôle"),
"Field.BookingPage": ("Booking page", "Page de réservation"),

"Validation.Required": ("Enter {0}.", "Le champ « {0} » est obligatoire."),
"Validation.Email": ("Enter a valid email address.", "Saisissez une adresse e-mail valide."),
"Validation.Length": ("{0} must be between {2} and {1} characters.", "Le champ « {0} » doit contenir entre {2} et {1} caractères."),
"Validation.MaxLength": ("{0} must be {1} characters or fewer.", "Le champ « {0} » doit contenir au plus {1} caractères."),
"Validation.PasswordLength": ("Your password must be at least {2} characters.", "Votre mot de passe doit contenir au moins {2} caractères."),
"Validation.PasswordMismatch": ("The passwords don’t match.", "Les mots de passe ne correspondent pas."),
"Validation.AcceptTerms": ("You need to agree to the terms to continue.", "Vous devez accepter les conditions pour continuer."),

"Error.BusinessNameInvalid": ("Enter a business name between 2 and 200 characters.", "Saisissez un nom d’établissement de 2 à 200 caractères."),
"Error.CurrencyNotSupported": ("Choose GBP or EUR.", "Choisissez GBP ou EUR."),
"Error.CultureNotSupported": ("Choose a supported language.", "Choisissez une langue prise en charge."),
"Error.TimeZoneInvalid": ("Choose a time zone from the list.", "Choisissez un fuseau horaire dans la liste."),
"Error.SlugInvalid": ("That booking page address isn’t valid.", "Cette adresse de page de réservation n’est pas valide."),
"Error.SlugUnavailable": ("That booking page address is already taken.", "Cette adresse de page de réservation est déjà utilisée."),
"Error.ValidationFailed": ("Something in the form isn’t valid. Please check and try again.", "Un élément du formulaire n’est pas valide. Vérifiez et réessayez."),
"Error.ConcurrencyConflict": ("Someone else changed this while you were editing. Reload the page to see the latest version.", "Quelqu’un d’autre a modifié ces informations pendant que vous les éditiez. Rechargez la page pour voir la dernière version."),

"Identity.Generic": ("We couldn’t complete that. Please check the details and try again.", "Impossible de terminer l’opération. Vérifiez les informations et réessayez."),
"Identity.DuplicateUserName": ("An account with this email address already exists.", "Un compte existe déjà avec cette adresse e-mail."),
"Identity.DuplicateEmail": ("An account with this email address already exists.", "Un compte existe déjà avec cette adresse e-mail."),
"Identity.InvalidEmail": ("Enter a valid email address.", "Saisissez une adresse e-mail valide."),
"Identity.InvalidUserName": ("Enter a valid email address.", "Saisissez une adresse e-mail valide."),
"Identity.PasswordTooShort": ("Your password must be at least 10 characters.", "Votre mot de passe doit contenir au moins 10 caractères."),
"Identity.PasswordRequiresDigit": ("Your password needs at least one number.", "Votre mot de passe doit contenir au moins un chiffre."),
"Identity.PasswordRequiresLower": ("Your password needs at least one lower-case letter.", "Votre mot de passe doit contenir au moins une minuscule."),
"Identity.PasswordRequiresUpper": ("Your password needs at least one capital letter.", "Votre mot de passe doit contenir au moins une majuscule."),
"Identity.PasswordMismatch": ("Your current password is incorrect.", "Votre mot de passe actuel est incorrect."),
"Identity.InvalidToken": ("This link isn’t valid or has expired.", "Ce lien n’est pas valide ou a expiré."),
"Identity.ConcurrencyFailure": ("Your account was changed elsewhere. Please try again.", "Votre compte a été modifié ailleurs. Veuillez réessayer."),

"Role.BusinessOwner": ("Owner", "Propriétaire"),
"Role.BusinessManager": ("Manager", "Responsable"),
"Role.Receptionist": ("Receptionist", "Réceptionniste"),
"Role.StaffMember": ("Staff member", "Membre du personnel"),
"Role.ReadOnly": ("Read only", "Lecture seule"),

"Currency.GBP": ("Pound sterling (GBP)", "Livre sterling (GBP)"),
"Currency.EUR": ("Euro (EUR)", "Euro (EUR)"),

"Status.Title": ("Something went wrong", "Un problème est survenu"),
"Status.403": ("You don’t have access to this page.", "Vous n’avez pas accès à cette page."),
"Status.404": ("We couldn’t find that page.", "Page introuvable."),
"Status.429": ("Too many attempts. Please wait a minute and try again.", "Trop de tentatives. Patientez une minute et réessayez."),
"Status.500": ("Something went wrong on our side. Please try again.", "Un problème est survenu de notre côté. Veuillez réessayer."),
"Status.Other": ("That request couldn’t be completed.", "Cette demande n’a pas pu aboutir."),

"Term.Appointment.Singular": ("Appointment", "Rendez-vous"),
"Term.Appointment.Plural": ("Appointments", "Rendez-vous"),
"Term.Customer.Singular": ("Customer", "Client"),
"Term.Customer.Plural": ("Customers", "Clients"),
"Term.Staff.Singular": ("Staff member", "Membre du personnel"),
"Term.Staff.Plural": ("Staff", "Personnel"),
"Term.Service.Singular": ("Service", "Prestation"),
"Term.Service.Plural": ("Services", "Prestations"),
"Term.Location.Singular": ("Location", "Lieu"),
"Term.Location.Plural": ("Locations", "Lieux"),
"Term.Resource.Singular": ("Resource", "Ressource"),
"Term.Resource.Plural": ("Resources", "Ressources"),
"Term.Session.Singular": ("Session", "Séance"),
"Term.Session.Plural": ("Sessions", "Séances"),
"Term.Recipient.Singular": ("Recipient", "Bénéficiaire"),
"Term.Recipient.Plural": ("Recipients", "Bénéficiaires"),

"Settings.Industry": ("Your industry", "Votre secteur d’activité"),
"Settings.Industry.Help": ("Your industry sets up your diary, booking rules and the words KeyBooker uses. Changing it later adds the new industry’s fields and keeps everything you already have.", "Votre secteur configure votre agenda, vos règles de réservation et le vocabulaire utilisé par KeyBooker. Si vous le changez plus tard, les champs du nouveau secteur sont ajoutés et vos données sont conservées."),
"Settings.Industry.Choose": ("Choose your industry", "Choisissez votre secteur"),
"Settings.Industry.Save": ("Use this industry", "Utiliser ce secteur"),
"Settings.Industry.Saved": ("Industry saved. Your diary has been set up for it.", "Secteur enregistré. Votre agenda a été configuré en conséquence."),
"Settings.Industry.Current": ("Current industry: {0}", "Secteur actuel : {0}"),
"Error.IndustryNotAvailable": ("That industry isn’t available yet. Please choose another.", "Ce secteur n’est pas encore disponible. Veuillez en choisir un autre."),
"Dashboard.Setup": ("Your diary setup", "Configuration de votre agenda"),
"Dashboard.Setup.Industry": ("Industry", "Secteur"),
"Dashboard.Setup.Template": ("Diary template", "Modèle d’agenda"),
"Dashboard.Setup.Terms": ("Words we use", "Vocabulaire utilisé"),
"Dashboard.Setup.None": ("Choose your industry so we can set up your diary.", "Choisissez votre secteur pour que nous configurions votre agenda."),
"Dashboard.Setup.Choose": ("Choose your industry", "Choisir votre secteur"),
}

HEADER = '''<?xml version="1.0" encoding="utf-8"?>
<!-- Generated by tools/generate-resx.py. Edit the table there, then regenerate. -->
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
'''

def write(path, index):
    lines = [HEADER]
    for key in sorted(S):
        lines.append(f'  <data name="{escape(key)}" xml:space="preserve"><value>{escape(S[key][index])}</value></data>\n')
    lines.append('</root>\n')
    pathlib.Path(path).write_text(''.join(lines), encoding='utf-8')

root = pathlib.Path(__file__).resolve().parent.parent / 'src' / 'Booker.Web' / 'Resources' / 'Localization'
root.mkdir(parents=True, exist_ok=True)
write(root / 'SharedResource.resx', 0)
write(root / 'SharedResource.fr.resx', 1)
print(f'{len(S)} keys written')
