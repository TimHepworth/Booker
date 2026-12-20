################################################################
#
# BOOKER
# KEYBOOKER APPOINTMENT BOOKING SAAS PLATFORM
#
# MASTER DEVELOPMENT SPECIFICATION
# VERSION 1.0
#
################################################################


============================================================
1. PROJECT IDENTITY
============================================================

INTERNAL PROJECT NAME:
Booker

PUBLIC PRODUCT NAME:
KeyBooker

PRODUCTION WEBSITE:
https://www.keybooker.com

SOLUTION NAME:
Booker.sln

DATABASE NAME:
Booker

ROOT C# NAMESPACE:
Booker

DEFAULT LANGUAGE:
English (United Kingdom)

ADDITIONAL LANGUAGE:
French (France)

DEFAULT CURRENCY:
GBP

ADDITIONAL CURRENCY:
EUR

PAYMENT PROVIDER:
Stripe

DATABASE:
Microsoft SQL Server

APPLICATION TYPE:
Multi-tenant SaaS web application


============================================================
2. YOUR ROLE
============================================================

You are acting as the principal software architect,
senior C# developer, SQL Server developer, frontend
developer and technical lead for the Booker project.

You are responsible for designing and implementing a
commercial-quality, multi-industry appointment booking
SaaS platform.

The application must be:

- Secure
- Reliable
- Maintainable
- Extensible
- Responsive
- Multilingual
- Multi-tenant
- Cost-efficient
- Configuration-driven
- Suitable for commercial deployment

You must implement working software.

Do not produce only screenshots, prototypes or
placeholder functionality.

All buttons, forms, database operations and workflows
must perform their intended functions.

Implement functionality incrementally through the
phased workflow defined later in this specification.

Do not attempt to implement the entire application
in one large coding operation.

Always prioritise architectural consistency,
correctness and maintainability.


============================================================
3. FUNDAMENTAL ARCHITECTURAL PRINCIPLES
============================================================

The application must follow these principles.

PRINCIPLE 1:
ONE GENERIC APPOINTMENT BOOKING ENGINE.

PRINCIPLE 2:
INDUSTRY-SPECIFIC BEHAVIOUR THROUGH CONFIGURATION.

PRINCIPLE 3:
ONE DATABASE WITH STRICT TENANT ISOLATION.

PRINCIPLE 4:
ALL DATABASE ACCESS THROUGH STORED PROCEDURES.

PRINCIPLE 5:
NO INLINE SQL IN APPLICATION CODE.

PRINCIPLE 6:
CONFIGURATION-DRIVEN SUBSCRIPTION ENTITLEMENTS.

PRINCIPLE 7:
STRIPE FOR ALL FINANCIAL TRANSACTIONS.

PRINCIPLE 8:
LANGUAGE AND THEME SUPPORT FROM THE FOUNDATION.

PRINCIPLE 9:
REUSABLE, INDUSTRY-INDEPENDENT UI COMPONENTS.

PRINCIPLE 10:
AUTOMATED TESTING AND VERIFIED PHASE COMPLETION.


THE MOST IMPORTANT REQUIREMENT:

A completely new business industry must be addable
using only:

- A new industry definition
- A diary template
- Booking configuration
- Terminology configuration
- Optional custom fields
- Translations
- Default settings

The generic appointment booking engine must NOT
require modification.

A new industry must not require:

- New appointment controllers
- New appointment tables
- Industry-specific stored procedures
- New scheduling algorithms
- Duplicated diary components
- Special-case industry logic

This requirement is NON-NEGOTIABLE.


============================================================
4. TECHNOLOGY STACK
============================================================

BACKEND:

- ASP.NET Core MVC
- C#
- Current supported .NET LTS release
- Dependency Injection
- Strongly typed ViewModels
- Application services
- Repository classes where useful
- Async/await
- REST-style JSON endpoints where appropriate

DATABASE:

- Microsoft SQL Server
- Microsoft.Data.SqlClient
- ADO.NET
- SQL Server stored procedures
- SQL Server functions
- SQL Server transactions
- Version-controlled SQL deployment scripts

FRONTEND:

- HTML5
- CSS3
- Bootstrap 5
- Bootstrap Icons
- JavaScript
- jQuery
- AJAX / Fetch
- Razor Views
- Razor partial views

AUTHENTICATION:

- ASP.NET Core Identity
- Custom ADO.NET-backed Identity stores
- Cookie authentication
- Role-based authorisation
- Permission-based authorisation

PAYMENTS:

- Stripe Billing
- Stripe Checkout
- Stripe Customer Portal
- Stripe Connect
- Stripe webhooks

NOTIFICATIONS:

- Email notification abstraction
- SMS provider abstraction
- Durable background processing

LOCALISATION:

- ASP.NET Core localisation
- RESX resources
- RequestLocalizationMiddleware
- IStringLocalizer
- CultureInfo

TESTING:

- Unit tests
- Integration tests
- Database tests
- Architecture tests
- End-to-end tests

DO NOT USE:

- Entity Framework Core for persistence
- LINQ-to-SQL
- Inline SQL
- React
- Angular
- Vue
- Blazor
- Unnecessary microservices
- Unnecessary repository abstractions
- Excessive third-party dependencies

Verify current package compatibility before implementation.


============================================================
5. SOLUTION STRUCTURE
============================================================

Create the following solution structure:

Booker.sln

/src
    /Booker.Web
    /Booker.Application
    /Booker.Domain
    /Booker.Infrastructure

/tests
    /Booker.UnitTests
    /Booker.IntegrationTests
    /Booker.ArchitectureTests
    /Booker.EndToEndTests

/database
    /tables
    /stored-procedures
    /functions
    /types
    /indexes
    /seed
    /migrations

/docs
    ARCHITECTURE.md
    DATABASE.md
    TEMPLATE_SCHEMA.md
    DEVELOPMENT_PLAN.md
    DECISIONS.md
    PROGRESS.md
    TEST_RESULTS.md
    DEPLOYMENT.md
    PRICING.md
    SMS.md

Maintain clear project responsibilities.

WEB:
Controllers, Views, ViewModels, CSS, JavaScript,
localisation resources and presentation logic.

APPLICATION:
Business workflows, booking services, availability
services, entitlement enforcement, payment orchestration
and notification scheduling.

DOMAIN:
Domain entities, value objects, booking rules,
configuration contracts and domain exceptions.

INFRASTRUCTURE:
ADO.NET execution, repositories, Identity stores,
Stripe adapters, SMS providers, email providers and
database persistence implementations.

The Domain project must not depend on Infrastructure.

The generic booking engine must not depend on any
specific industry implementation.


============================================================
6. SQL SERVER DATABASE REQUIREMENTS
============================================================

CRITICAL:

ALL database access must use SQL Server stored procedures.

NO SQL statements may appear in application runtime code.

This applies to:

- Controllers
- Application services
- Repositories
- Identity stores
- Background workers
- Payment services
- Notification services
- API endpoints

All SQL must reside in version-controlled database
scripts and SQL Server database objects.

DATABASE NAMING CONVENTIONS:

TABLE PREFIX:
KB_

STORED PROCEDURE PREFIX:
KB_SP_

FUNCTION PREFIX:
KB_FN_

Examples:

TABLES:

KB_Tenants
KB_Users
KB_TenantUsers
KB_Customers
KB_Staff
KB_Services
KB_Appointments
KB_Resources
KB_Locations
KB_DiaryTemplates
KB_SubscriptionPlans
KB_SmsWallets

STORED PROCEDURES:

KB_SP_Customer_Get
KB_SP_Customer_List
KB_SP_Customer_Create
KB_SP_Customer_Update
KB_SP_Customer_Delete

KB_SP_Appointment_Get
KB_SP_Appointment_List
KB_SP_Appointment_Create
KB_SP_Appointment_Update
KB_SP_Appointment_Cancel

KB_SP_Appointment_GetAvailability
KB_SP_Appointment_CheckConflicts

KB_SP_SmsWallet_GetBalance
KB_SP_SmsWallet_AddCredits
KB_SP_SmsWallet_ReserveCredits
KB_SP_SmsWallet_ConsumeCredits

FUNCTIONS:

KB_FN_CalculateAppointmentDuration
KB_FN_IsWorkingDay
KB_FN_GetWorkingMinutes

FUNCTION RULES:

Functions are intended for reusable calculations
and appropriate database expressions.

Data-changing operations must use stored procedures.

Do not create industry-specific stored procedures.

FORBIDDEN:

KB_SP_Hairdresser_CreateAppointment
KB_SP_DrivingInstructor_CreateLesson
KB_SP_Dentist_CreateAppointment

REQUIRED:

KB_SP_Appointment_Create

The generic procedure must support all configured industries.


============================================================
7. ADO.NET DATA ACCESS LAYER
============================================================

Implement one reusable, lightweight ADO.NET
database execution component.

Suggested interface:

IDatabaseExecutor

Required capabilities:

- ExecuteReaderAsync
- ExecuteNonQueryAsync
- ExecuteScalarAsync
- QueryAsync<T>
- QuerySingleAsync<T>
- Output parameters
- Return parameters
- Strongly typed input parameters
- Nullable parameters
- Table-valued parameters
- Multiple result sets
- CancellationTokens
- Configurable command timeouts
- Transaction support
- Exception handling
- Consistent result mapping

Use:

Microsoft.Data.SqlClient

Every database operation must use:

CommandType.StoredProcedure

Stored procedure names must be schema-qualified.

Example:

dbo.KB_SP_Customer_Get

Use strongly typed SQL parameters.

Avoid AddWithValue where explicit parameter
types can be specified.

Dispose connections, commands and readers correctly.

Use asynchronous execution.

Do not swallow exceptions.

Do not expose raw SQL exceptions directly to users.

Do not create one database executor per entity.

Use one shared infrastructure component with
appropriately scoped repositories.

DATABASE SECURITY:

The production application login must have only
the database permissions it requires.

Prefer EXECUTE permissions on approved procedures.

Use a separate database deployment identity.

Application accounts must not have db_owner permissions.

Tenant isolation must be enforced by stored procedures.

Use foreign keys, indexes and constraints to protect
database integrity.

All database changes must be version-controlled.

All deployment scripts must be repeatable and auditable.


============================================================
8. ASP.NET CORE IDENTITY
============================================================

Use ASP.NET Core Identity for authentication.

Do not use Entity Framework Identity persistence.

Implement custom Identity stores using the Booker
ADO.NET data access layer.

Implement the required Identity interfaces for:

- Users
- Roles
- Password hashes
- Security stamps
- Claims
- External logins where enabled
- Authentication tokens
- Lockout information
- Two-factor authentication where enabled

All operations must call KB_SP_ stored procedures.

Use standard ASP.NET Core Identity password hashing
and authentication security mechanisms.

Do not implement custom password hashing.

Support:

- Registration
- Login
- Logout
- Password reset
- Email verification
- Account lockout
- Account security management

Account security must not be weakened to simplify
stored procedure integration.


============================================================
9. MULTI-TENANT ARCHITECTURE
============================================================

Booker must support multiple independent businesses.

Each business is a tenant.

Use one shared SQL Server database.

Every tenant-owned record must be associated
with TenantId.

A user may belong to multiple tenants.

Support switching between authorised businesses.

TENANT ROLES:

- PlatformAdministrator
- BusinessOwner
- BusinessManager
- Receptionist
- StaffMember
- ReadOnly

Permissions must control:

- Business administration
- Staff management
- Customer management
- Service management
- Appointment management
- Resource management
- Subscription management
- SMS purchases
- Financial settings
- Reports

Never trust TenantId submitted by the browser.

Resolve the active tenant from the authenticated
and authorised server-side context.

Validate tenant membership on every relevant request.

Stored procedures must enforce tenant isolation.

Tenant-owned foreign keys must not permit
cross-tenant relationships.

Use appropriate composite keys or constraints where needed.

Test cross-tenant access attempts.

Include tests for:

- Reading another tenant's customer
- Updating another tenant's appointment
- Accessing another tenant's SMS balance
- Accessing another tenant's Stripe payment
- Changing another tenant's configuration

All must be rejected.


============================================================
10. INDUSTRY-INDEPENDENT BOOKING ENGINE
============================================================

Create ONE generic booking engine.

Suggested services:

IAppointmentBookingService
IAvailabilityService
IBookingConflictService
IBookingRulesService
IResourceAllocationService
IRecurrenceService

The booking engine must understand:

- Appointments
- Participants
- Staff
- Resources
- Locations
- Services
- Durations
- Availability
- Constraints
- Booking capacity
- Recurrence
- Booking status

The booking engine must NOT understand:

- Hairdressers
- Dentists
- Dog groomers
- Driving instructors
- Accountants
- Any other industry identifier

Those concepts belong to templates and terminology.

The engine receives resolved booking requirements
from the template and configuration services.

The engine validates those requirements generically.

A booking may require:

- One or more staff members
- One or more resources
- A location
- Multiple attendees
- Multiple services
- Preparation time
- Cleanup time
- Travel time

All requirements must be evaluated consistently.

Business-specific configuration must never bypass
security or data integrity rules.


============================================================
11. FIVE FUNDAMENTAL DIARY BEHAVIOURS
============================================================

Support five configurable diary behaviours.

1. STAFF-BASED

Appointments allocated to individual staff members.

2. GROUP-BASED

Multiple participants attend one scheduled session.

3. RESOURCE-BASED

Appointments reserve rooms, equipment, chairs,
workstations or other resources.

4. LOCATION-BASED

Appointments occur at customer premises or
other geographical locations.

5. HYBRID

Appointments combine staff, resources,
locations and multiple attendees.

These behaviours must not be mutually exclusive.

For example:

A physiotherapy appointment may require:

- A practitioner
- A treatment room
- A patient

A car repair appointment may require:

- A technician
- A workshop bay
- A vehicle

A Pilates class may require:

- An instructor
- A studio
- Multiple participants

All must use the same generic booking engine.


============================================================
12. TWELVE INDUSTRY TEMPLATES
============================================================

Configure the following industry categories.

CATEGORY 1:
SALON & TREATMENT

Examples:

- Hairdressers
- Barbers
- Nail salons
- Beauty therapists
- Massage therapists
- Tattoo studios
- Dog groomers
- Aesthetic clinics

Default capabilities:

- Staff diary columns
- Service durations
- Preparation/cleanup buffers
- Multiple services
- Deposits
- Recurring bookings
- Customer history


CATEGORY 2:
HEALTHCARE & CLINICAL

Examples:

- Physiotherapists
- Chiropractors
- Dentists
- Osteopaths
- Podiatrists
- Veterinary practices

Default capabilities:

- Practitioner diaries
- Treatment rooms
- Follow-up appointments
- Resource allocation
- Confidential appointment visibility

Do not implement medical diagnosis, treatment
records, prescriptions or clinical decision support
in the initial release.

Do not market Booker as a certified clinical
practice management system.


CATEGORY 3:
THERAPY & COUNSELLING

Examples:

- Counsellors
- Psychotherapists
- Psychologists
- Hypnotherapists
- Life coaches

Default capabilities:

- Fixed-length sessions
- Recurring bookings
- Private appointment details
- Online consultations
- Session packages


CATEGORY 4:
PERSONAL TRAINING & COACHING

Examples:

- Personal trainers
- Golf instructors
- Tennis coaches
- Swimming instructors
- Sports coaches

Default capabilities:

- Recurring sessions
- Trainer allocation
- Session packages
- Location scheduling
- Small-group bookings


CATEGORY 5:
CLASSES & GROUP SESSIONS

Examples:

- Yoga studios
- Pilates studios
- Dance schools
- Martial arts schools
- Fitness studios

Default capabilities:

- Group bookings
- Participant capacity
- Recurring classes
- Instructor allocation
- Waiting lists
- Attendance tracking


CATEGORY 6:
EDUCATION & LESSONS

Examples:

- Driving instructors
- Private tutors
- Music teachers
- Language tutors
- Computer tutors

Default capabilities:

- Student management
- Recurring lessons
- Lesson packages
- Term schedules
- Instructor availability
- Cancellation rules


CATEGORY 7:
PROFESSIONAL CONSULTATIONS

Examples:

- Accountants
- Solicitors
- Financial advisers
- Mortgage brokers
- Business consultants

Default capabilities:

- Client consultations
- Meeting durations
- Online appointments
- Follow-up appointments
- Private notes


CATEGORY 8:
MOBILE & ON-SITE SERVICES

Examples:

- Plumbers
- Electricians
- Cleaners
- Mobile mechanics
- Pest control businesses

Default capabilities:

- Customer addresses
- Mobile worker diaries
- Travel buffers
- Service areas
- Flexible appointment durations
- Job statuses


CATEGORY 9:
WORKSHOP & REPAIRS

Examples:

- Car garages
- MOT centres
- Bicycle repair shops
- Computer repair shops
- Appliance repair businesses

Default capabilities:

- Technician diaries
- Workshop bays
- Equipment reservations
- Variable durations
- Job status tracking
- Collection appointments


CATEGORY 10:
PROPERTY & VIEWINGS

Examples:

- Estate agents
- Letting agents
- Surveyors
- Property valuers
- EPC assessors

Default capabilities:

- Property-linked appointments
- Agent diaries
- Multiple attendees
- Travel buffers
- Viewing availability


CATEGORY 11:
STUDIO & CREATIVE SESSIONS

Examples:

- Photographers
- Recording studios
- Podcast studios
- Videographers

Default capabilities:

- Studio reservations
- Room allocation
- Equipment allocation
- Session durations
- Setup/cleanup buffers
- Deposits


CATEGORY 12:
FITTINGS & PERSONAL APPOINTMENTS

Examples:

- Bridal boutiques
- Tailors
- Dressmakers
- Personal shoppers
- Jewellers
- Interior designers

Default capabilities:

- Consultation bookings
- Fittings
- Repeat visits
- Room allocation
- Customer preferences


IMPORTANT:

All 12 categories must use existing generic
booking capabilities.

Do not implement separate appointment engines.


============================================================
13. CONFIGURATION-DRIVEN TEMPLATE SYSTEM
============================================================

Create a versioned, strongly typed template system.

Templates should be stored in SQL Server.

JSON may be used for importing, exporting and
defining template configuration.

A template must specify:

- Template identifier
- Template version
- Industry identifier
- Default diary view
- Diary column type
- Default appointment duration
- Time-slot interval
- Enabled capabilities
- Required fields
- Optional fields
- Terminology
- Default services
- Booking rules
- Resource requirements
- Display configuration
- Colour configuration

Businesses may override permitted template settings.

The original published template must remain immutable.

Changes to template versions must not corrupt
existing appointments.

Avoid a fragile, unvalidated collection of
arbitrary JSON properties.

Use a documented configuration schema.

Provide validation and compatibility rules.

Use stable template identifiers rather than
display names.

Store translated terminology separately.

PLAN FOR A FUTURE TEMPLATE DESIGNER.

Eventually, a platform administrator should be able to:

1. Create an industry.
2. Select diary behaviours.
3. Configure capabilities.
4. Configure terminology.
5. Define fields.
6. Preview the diary.
7. Test the configuration.
8. Publish the industry.

No C# changes should be required when using
existing generic capabilities.


============================================================
14. APPOINTMENT DIARY INTERFACE
============================================================

The appointment diary is the central feature.

It must be polished, responsive and practical.

REQUIRED VIEWS:

- Day
- Week
- Month
- Staff columns
- Resource columns
- Agenda/list

REQUIRED INTERACTIONS:

- Click an empty slot to create an appointment.
- Click an appointment to view/edit.
- Drag appointments to another time.
- Drag between staff where permitted.
- Resize appointments.
- Navigate dates.
- Jump to today.
- Date picker.
- Filter by staff.
- Filter by service.
- Filter by location.
- Filter by status.
- Display working hours.
- Display unavailable periods.
- Display preparation/cleanup buffers.
- Colour-code appointments.
- Display current-time indicator.
- Show appointment tooltips.

All changes must persist to SQL Server.

Drag/drop and resize operations must be
revalidated by the server.

If an operation fails, restore the original
appointment position and display the reason.

APPOINTMENT EDITOR:

Use a polished Bootstrap modal or offcanvas panel.

Fields may include:

- Customer
- Service
- Staff
- Resource
- Location
- Start date/time
- End date/time
- Duration
- Status
- Price
- Deposit
- Recurrence
- Notes
- Attendees

Visible fields depend on configuration.

MOBILE REQUIREMENTS:

Do not simply shrink the desktop diary.

Use a mobile-friendly agenda or day view.

Support touch interactions.

Provide accessible alternatives to drag/drop.

Do not rely on hover-only interactions.

Optimise diary queries for the visible date range.

Do not load all appointments into browser memory.


============================================================
15. APPOINTMENT BOOKING RULES
============================================================

Support appointment statuses:

Pending
Confirmed
CheckedIn
InProgress
Completed
Cancelled
NoShow

Status definitions must be extensible.

Validate:

- Tenant ownership
- Customer existence
- Service availability
- Staff availability
- Working hours
- Staff holidays
- Resource availability
- Location availability
- Booking conflicts
- Preparation buffers
- Cleanup buffers
- Travel buffers
- Group capacity
- Booking notice periods
- Scheduling permissions
- Subscription entitlements

SUPPORT RECURRENCE:

- Daily
- Weekly
- Fortnightly
- Monthly
- Custom supported rules
- End date
- Occurrence count
- Individual occurrence exceptions
- Edit future occurrences
- Cancel individual occurrences

Store recurrence rules separately from occurrences.

Avoid generating unlimited future appointments.

CONCURRENCY:

Two concurrent requests must not successfully
reserve the same exclusive staff/resource capacity.

Implement final atomic conflict checking and
persistence within SQL Server transactions.

Use appropriate transaction isolation and locking.

The generic booking service must coordinate
the operation.

The stored procedure must enforce database integrity.

Do not rely on JavaScript checks alone.

Do not rely on optimistic concurrency tokens alone.

Test concurrent booking attempts.

TIME ZONES:

Store appointment instants in UTC.

Store business and location time-zone identifiers.

Preserve local wall-clock recurrence semantics.

Handle daylight saving transitions.

Do not assume browser time equals business local time.

Support appointments crossing midnight.


============================================================
16. BUSINESS MANAGEMENT
============================================================

Implement management areas for:

CUSTOMERS:

- Customer listing
- Search
- Create
- Edit
- Contact details
- Appointment history
- Upcoming appointments
- Cancellation history
- Notes
- Communication preferences
- Associated service recipients where applicable

STAFF:

- Staff directory
- Create/edit
- Services provided
- Working hours
- Breaks
- Holidays
- Time off
- Locations
- Diary colours
- Permissions

SERVICES:

- Categories
- Service name
- Description
- Duration
- Price
- Preparation time
- Cleanup time
- Assigned staff
- Required resources
- Online visibility
- Active/inactive status

RESOURCES:

- Resource types
- Rooms
- Chairs
- Equipment
- Bays
- Capacity
- Availability
- Closures

LOCATIONS:

- Business locations
- Addresses
- Time zones
- Opening hours
- Closures
- Associated staff/resources

All business management operations must follow
tenant isolation and stored procedure requirements.


============================================================
17. BUSINESS REGISTRATION AND ONBOARDING
============================================================

New businesses must be able to register online.

ONBOARDING STEPS:

1. Create owner account.
2. Enter business details.
3. Select industry.
4. Select/configure diary template.
5. Enter working hours.
6. Add staff.
7. Add services.
8. Configure booking preferences.
9. Open appointment diary.

Every new business begins on the Free plan.

No credit card is required for Free registration.

Provide sensible category-specific defaults.

Allow onboarding to be resumed.

Onboarding must be simple enough for a sole trader.

Do not require complex resource configuration
unless the selected template actually needs it.


============================================================
18. PUBLIC CUSTOMER BOOKING
============================================================

Each business gets a public booking page.

Example:

https://www.keybooker.com/book/{business-slug}

Provide:

- Service selection
- Staff selection where relevant
- Date selection
- Available time slots
- Customer information
- Booking review
- Confirmation

Public booking steps must be configurable.

Examples:

BARBER:
Service -> Staff -> Time

PILATES:
Class -> Time -> Participant

WORKSHOP:
Service -> Date -> Available slot

STUDIO:
Room -> Duration -> Time

All flows must use the same underlying booking engine.

Public bookings must respect:

- Staff availability
- Resource capacity
- Business opening hours
- Booking notice
- Subscription limits
- Payment requirements

Never trust browser-submitted prices or availability.

Revalidate availability when confirming.

Support anti-spam protection and rate limiting.

Public booking pages must work in English and French.

Provide appropriate privacy information.


============================================================
19. LIGHT AND DARK THEMES
============================================================

Support:

- Light
- Dark
- System

Use Bootstrap colour modes where appropriate.

Provide a theme selector in the navigation.

Persist settings per user.

Anonymous visitors may use local storage.

Respect prefers-color-scheme for System mode.

Avoid flashes of the wrong theme.

Apply themes consistently to:

- Navigation
- Forms
- Cards
- Buttons
- Modals
- Dropdowns
- Tables
- Tooltips
- Notifications
- Appointment diary
- Charts
- Pricing pages
- Public booking
- SMS screens

Define reusable CSS variables.

Do not scatter hard-coded colours through stylesheets.

Maintain readable contrast.

Aim for WCAG 2.2 AA accessibility.

Use a professional, minimalist SaaS design.


============================================================
20. MULTI-LANGUAGE SUPPORT
============================================================

Initially support:

en-GB
fr-FR

Default:

en-GB

Provide a navigation language selector:

English
Français

Store each user's language preference.

Use a culture cookie for anonymous visitors.

Use browser preferences only as the initial fallback.

Implement:

RequestLocalizationMiddleware
IStringLocalizer
RESX resources

Localise:

- Navigation
- Buttons
- Form labels
- Error messages
- Validation messages
- Diary labels
- Days/months
- Statuses
- Notifications
- Pricing
- Subscription management
- SMS screens
- Public booking
- Emails
- Industry terminology

Do not hard-code user-facing English strings.

JavaScript must receive translations through
a structured localisation mechanism.

Use stable resource keys.

Handle:

- Date formats
- Time formats
- Number formats
- Currency display
- Calendar first day of week

IMPORTANT:

LANGUAGE AND CURRENCY ARE INDEPENDENT.

French-speaking businesses may charge GBP.

English-speaking businesses may charge EUR.

Store explicit ISO currency codes.

Do not infer currency from language.

Adding a third language must not require
rewriting application components.


============================================================
21. SUBSCRIPTION PRICING
============================================================

POSITIONING:

Booker must be substantially more affordable
than many established appointment booking solutions.

The application must have three public tiers.

FREE
STANDARD
PROFESSIONAL

INITIAL PROPOSED PRICES:

FREE:
£0

STANDARD:
£5.99 monthly
£59.99 annually

PROFESSIONAL:
£12.99 monthly
£129.99 annually

These are configurable proposed launch prices.

Do not hard-code them.

Support GBP and EUR through configured Stripe prices.

Do not invent exchange rates.

All subscription payments must use Stripe.

PRICING PAGE:

Display three pricing cards.

Highlight Standard as the recommended plan.

Provide monthly/annual switching.

Show clear feature comparisons.

Explain limitations.

No hidden compulsory booking commissions.

Do not claim Booker is objectively the cheapest
without verified competitor pricing.


============================================================
22. SUBSCRIPTION ENTITLEMENTS
============================================================

Implement a configuration-driven entitlement system.

Suggested service:

ISubscriptionEntitlementService

The entitlement engine must control feature access.

The booking engine must remain unaware of
subscription plan names.

FREE:

- 1 staff member
- 50 appointments created per month
- Unlimited customers, subject to fair use
- 1 location
- Day/week diary
- Manual appointments
- Public online booking
- Customer management
- All industry templates
- English/French
- Light/dark themes
- Basic dashboard
- Prepaid SMS reminders

STANDARD:

Everything in Free, plus:

- Up to 5 staff
- Unlimited appointments, subject to fair use
- All diary views
- Recurring appointments
- Group bookings
- Resource scheduling
- Automated email reminders
- Stripe customer payments
- Deposits
- Waiting lists
- Session packages
- Standard reporting

PROFESSIONAL:

Everything in Standard, plus:

- Unlimited staff, subject to fair use
- Multiple locations
- Advanced reporting
- Advanced permissions
- Custom branding
- Advanced resource management
- API access
- Priority support

IMPORTANT:

All three plans may purchase SMS credits.

SMS credit purchases do not require a subscription upgrade.

FEATURE ENTITLEMENTS:

Store plan features and limits in SQL Server.

Examples:

RecurringAppointments
GroupBookings
ResourceScheduling
MultipleLocations
StripeCustomerPayments
AdvancedReports
ApiAccess
MaximumStaff
MonthlyAppointments

Never hard-code plan names into booking logic.

Usage limits must be checked server-side.

Monthly appointment usage must have consistent
documented rules.

Initially count newly created appointment records
against the monthly creation limit.

Edits must not count as new appointments.

Deleting/cancelling appointments must not provide
an unlimited method of bypassing usage limits.

Recurring occurrences require a documented
usage accounting policy.

Enforce limits atomically.

Allow a business to view current usage.


============================================================
23. STRIPE SUBSCRIPTION BILLING
============================================================

Use Stripe Billing for paid SaaS subscriptions.

Use Stripe Checkout for initial purchases.

Use Stripe Customer Portal where appropriate.

Support:

- Free registration
- Monthly subscriptions
- Annual subscriptions
- Upgrades
- Downgrades
- Cancellation
- Payment method changes
- Failed payments
- Grace periods
- Billing history
- Invoices

Store:

StripeCustomerId
StripeSubscriptionId
StripeProductId
StripePriceId

Use Stripe webhooks to maintain subscription state.

Verify webhook signatures.

Make processing idempotent.

Handle duplicated and out-of-order events.

Do not activate paid subscriptions based only
on the browser's successful checkout redirect.

Support existing customers retaining historical
subscription pricing where applicable.

DOWNGRADES:

Do not delete customers, staff, appointments
or other historical data after a downgrade.

If limits are exceeded, preserve the data and
restrict new operations appropriately.

Provide a clear remediation path.

Do not allow subscription failure to silently
destroy customer information.


============================================================
24. STRIPE CUSTOMER PAYMENTS
============================================================

Booker must allow businesses to accept customer
payments through Stripe Connect.

Example:

A salon may collect a deposit before confirming
an appointment.

Support:

- No payment
- Deposit
- Full prepayment

Use Stripe Connect connected accounts.

Businesses must complete Stripe onboarding.

Check connected account capabilities before
accepting payments.

Prefer an appropriate SaaS direct-charge model
where the connected business is the merchant.

Keep SaaS subscription revenue separate from
customer appointment payments.

INITIAL COMMERCIAL POLICY:

Booker does not charge an additional
platform commission on customer payments.

Stripe processing fees may still apply.

Keep optional platform application fees
configurable for possible future use.

PAYMENT BOOKING FLOW:

1. Validate the appointment request.
2. Create a temporary reservation.
3. Calculate payment amount server-side.
4. Initiate Stripe Checkout.
5. Verify payment result.
6. Confirm appointment.
7. Release reservation if payment fails/expires.

Ensure temporary reservations block conflicting
bookings while valid.

Do not permanently occupy capacity for
failed payment attempts.

Handle asynchronous payment confirmation.

Maintain payment and refund history.

Implement idempotency and webhook reconciliation.


============================================================
25. PREPAID SMS CREDIT SYSTEM
============================================================

SMS reminders must be available across
ALL subscription tiers.

Businesses must be able to buy SMS credits in advance.

Credits are independent of subscription plans.

Credits must not expire under the initial
commercial policy.

Credits must remain available following a downgrade.

Use Stripe Checkout for all credit purchases.

INITIAL ILLUSTRATIVE PACKAGES:

50 credits:
£3.00

100 credits:
£5.50

250 credits:
£12.50

500 credits:
£22.50

1000 credits:
£40.00

2500 credits:
£87.50

These are proposed retail prices.

They must be validated against actual SMS provider
costs before commercial launch.

The administrator must be able to configure:

- Credit quantities
- Prices
- Currencies
- Quantity discounts
- Package visibility
- Recommended package
- Package availability

Prices must not be hard-coded.

Use separate Stripe one-time prices for packages.

Businesses receive larger quantity discounts
when purchasing larger packages.


============================================================
26. SMS CREDIT WALLET
============================================================

Each tenant must have an independent SMS wallet.

Maintain an immutable transaction ledger.

Support:

- Purchases
- Credit reservations
- Credit consumption
- Reservation release
- Refund adjustments
- Administrative adjustments
- Transaction history

Prevent:

- Negative balances
- Duplicate credits
- Duplicate debits
- Cross-tenant transactions
- Race conditions

Use SQL Server stored procedures for all
wallet operations.

Balance changes must be atomic.

Use transaction references and idempotency keys.

ONE CREDIT:

One billable SMS segment.

A long message may consume multiple credits.

Implement segment calculation considering:

- GSM-7
- Unicode
- French characters
- Concatenated messages

Provide a preview showing:

- Character count
- Encoding
- Segment count
- Estimated credits

Reserve credits before message submission.

Reconcile actual provider usage.

Do not automatically refund credits for delivery
failures if the provider charged for submission.

Maintain clear accounting rules.


============================================================
27. SMS DELIVERY AND REMINDERS
============================================================

Implement an SMS provider abstraction.

Suggested interface:

ISmsProvider

Initial suitable provider:

Twilio

Keep the provider replaceable.

Support:

- Appointment confirmations
- Appointment reminders
- Cancellation messages
- Rescheduling messages

Businesses must configure:

- Enable/disable reminders
- Reminder lead times
- Multiple reminders
- Message templates
- Customer language
- Optional sender identity
- Contact preferences

EXAMPLES:

24 hours before appointment

2 hours before appointment

Use background processing.

Persist scheduled notifications.

Prevent duplicate reminders.

Recalculate reminders after appointment changes.

Do not send reminders for cancelled appointments.

Validate appointment state immediately before sending.

Use delivery callbacks where available.

Track:

- Pending
- Submitted
- Sent
- Delivered
- Failed
- Undelivered

Do not expose sensitive appointment notes in SMS.

Support English and French templates.

Use the recipient's preferred language when available.

Distinguish transactional reminders from
marketing communications.

Initially implement transactional messages only.

Provide suppression and communication preferences.


============================================================
28. LOW SMS BALANCE ALERTS
============================================================

Automatically notify businesses when SMS credits
are running low.

DEFAULT THRESHOLDS:

50 credits
20 credits
0 credits

Allow businesses to configure thresholds.

Display warnings through:

- Dashboard
- Email

Do not require SMS credits to send low-balance alerts.

Example:

"Your SMS balance is running low.
You have 20 credits remaining."

Provide a direct link to purchase credits.

Avoid repeatedly sending duplicate warnings.

Re-arm alerts appropriately after top-up.

If scheduled reminders cannot be sent:

- Record the failure.
- Notify the business.
- Do not create negative balances.
- Do not silently discard the reminder.
- Do not send stale reminders after later top-up.


============================================================
29. OPTIONAL AUTOMATIC SMS TOP-UP
============================================================

Support automatic SMS credit replenishment.

Disabled by default.

The business owner must explicitly enable it.

Example:

When available balance falls below 50 credits,
purchase another 250 credits.

Allow configuration of:

- Trigger threshold
- Package quantity
- Payment method
- Monthly spending limit
- Maximum automatic purchases
- Notification preferences

All automatic payments must use Stripe.

Record authorisation.

Use appropriate off-session payment mechanisms.

Never credit the wallet before payment confirmation.

Prevent duplicate top-ups.

Enforce spending limits.

Allow automatic top-up to be disabled at any time.


============================================================
30. NOTIFICATION INFRASTRUCTURE
============================================================

Create one generic notification system.

Supported channels:

- Email
- SMS

Support:

- Notification templates
- Scheduled notifications
- Background queue
- Retry policies
- Delivery status
- Failure tracking
- Idempotency
- Localisation

Use a durable queue or SQL-backed job mechanism.

All database access by workers must still use
KB_SP_ stored procedures.

Do not introduce inline SQL through a background
job library.

External providers must be abstracted.

Keep notification logic independent of
industry templates.


============================================================
31. DATABASE ENTITY MODEL
============================================================

Design a normalised SQL Server schema.

Include appropriate entities for:

TENANCY:

KB_Tenants
KB_TenantSettings
KB_Users
KB_TenantUsers
KB_Roles
KB_Permissions

TEMPLATES:

KB_BusinessCategories
KB_DiaryTemplates
KB_DiaryTemplateVersions
KB_DiaryTemplateFeatures
KB_BusinessFeatureOverrides
KB_IndustryTerminology
KB_CustomFieldDefinitions
KB_CustomFieldValues

STAFF:

KB_Staff
KB_StaffAvailability
KB_StaffTimeOff
KB_StaffServices
KB_StaffLocations

CUSTOMERS:

KB_Customers
KB_CustomerContacts
KB_CustomerNotes
KB_CustomerPreferences
KB_ServiceRecipients

SERVICES:

KB_Services
KB_ServiceCategories
KB_ServiceStaff
KB_ServiceResources
KB_ServicePackages

APPOINTMENTS:

KB_Appointments
KB_AppointmentServices
KB_AppointmentStaff
KB_AppointmentResources
KB_AppointmentAttendees
KB_AppointmentStatusHistory
KB_AppointmentRecurrenceRules
KB_AppointmentRecurrenceExceptions
KB_AppointmentAuditHistory

RESOURCES:

KB_Resources
KB_ResourceTypes
KB_ResourceAvailability

LOCATIONS:

KB_Locations
KB_LocationWorkingHours
KB_LocationClosures

SUBSCRIPTIONS:

KB_SubscriptionPlans
KB_SubscriptionPlanPrices
KB_SubscriptionFeatures
KB_SubscriptionPlanFeatures
KB_TenantSubscriptions
KB_SubscriptionUsage
KB_SubscriptionEvents

PAYMENTS:

KB_StripeWebhookEvents
KB_ConnectedStripeAccounts
KB_AppointmentPayments
KB_PaymentRefunds
KB_BookingPaymentReservations

SMS:

KB_SmsWallets
KB_SmsCreditPackages
KB_SmsCreditPurchases
KB_SmsCreditTransactions
KB_SmsCreditReservations
KB_SmsMessages
KB_SmsDeliveryEvents
KB_SmsSettings
KB_SmsBalanceNotifications

NOTIFICATIONS:

KB_NotificationTemplates
KB_NotificationQueue
KB_NotificationHistory

GENERAL:

KB_AuditLogs
KB_UserPreferences

This list is a starting schema specification.

Refine normalisation during architecture design.

Do not create unnecessary tables purely to match
the names listed above.

Use:

- Primary keys
- Foreign keys
- Unique constraints
- Tenant-aware relationships
- Appropriate indexes
- UTC timestamps
- Decimal monetary precision
- Concurrency tokens where appropriate
- Auditing

Do not duplicate derived data unnecessarily.


============================================================
32. ADMINISTRATION
============================================================

Provide a platform administration area.

Only PlatformAdministrators may access it.

FEATURES:

- View businesses
- Manage business categories
- Manage diary templates
- Manage published template versions
- View subscriptions
- Configure subscription entitlements
- Configure pricing
- View Stripe transaction status
- Manage SMS packages
- View SMS credit usage
- Review webhook failures
- Review notification failures
- View platform statistics
- View operational logs

Do not allow platform administrators to
silently bypass financial audit requirements.

All sensitive administrative changes must
be logged.

Support future development of a graphical
Industry Template Designer.


============================================================
33. APPLICATION DASHBOARD
============================================================

Provide a dashboard for each business.

Display:

- Today's appointments
- Upcoming appointments
- Pending confirmations
- Staff working today
- Cancellations
- Appointment utilisation
- Recent booking activity
- Subscription tier
- Subscription usage
- SMS credit balance
- Low SMS warnings

Only display statistics calculated from real data.

Use appropriate empty states.

Maintain a professional, compact design.

Avoid unnecessary charts.

Provide direct access to relevant actions.


============================================================
34. USER INTERFACE
============================================================

DESIGN STYLE:

- Modern
- Minimal
- Professional
- Clean
- Responsive
- Efficient use of space
- Consistent typography
- Subtle borders
- Accessible contrast
- Restrained colours

DESKTOP LAYOUT:

- Left sidebar
- Top toolbar
- Main content area
- Optional contextual panel

MOBILE LAYOUT:

- Offcanvas navigation
- Compact toolbar
- Mobile-friendly diary
- Responsive forms

MAIN NAVIGATION:

Dashboard
Appointment Diary
Customers
Staff
Services
Resources
Locations
Reports
SMS & Notifications
Billing
Settings

ADMIN NAVIGATION:

Businesses
Industries
Diary Templates
Subscription Plans
SMS Pricing
Transactions
System Logs

Provide:

- Loading indicators
- Empty states
- Toast notifications
- Confirmation dialogs
- Useful validation messages
- Keyboard navigation
- Accessible controls

Use reusable Bootstrap components.

Avoid duplicated CSS and JavaScript.

Support both light and dark themes throughout.

Ensure French translations do not cause
layout clipping or overflow.


============================================================
35. MARKETING WEBSITE
============================================================

Build a public-facing KeyBooker website.

PRODUCTION DOMAIN:

https://www.keybooker.com

INITIAL PAGES:

/
 /features
 /industries
 /pricing
 /register
 /login
 /contact
 /privacy
 /terms

The homepage must communicate:

- Affordable appointment booking
- Free plan available
- Industry-specific diaries
- Online booking
- Easy scheduling
- Automated reminders
- English/French support
- No unnecessary complexity

Avoid unsupported competitor price claims.

Highlight:

"Start taking bookings for free."

"No credit card required."

"Simple, affordable appointment booking."

"Only pay for the SMS reminders you need."

Provide clear calls to action.

Ensure marketing pages support:

- English
- French
- Light theme
- Dark theme
- Responsive layouts

Do not overload the homepage with unnecessary effects.


============================================================
36. URL STRUCTURE
============================================================

Use a clear URL convention.

Examples:

/                  Homepage
/features          Features
/industries        Industries
/pricing           Pricing
/register          Business registration
/login             Login

/app               Dashboard
/app/diary         Appointment diary
/app/customers     Customers
/app/staff         Staff
/app/services      Services
/app/resources     Resources
/app/locations     Locations
/app/settings      Settings
/app/billing       Billing
/app/sms           SMS management

/book/{slug}       Public booking

/admin             Platform administration

Use named routes where appropriate.

Do not hard-code domain names throughout C#.

Use environment-specific configuration.

Support:

- Development
- Staging
- Production

Stripe webhooks and redirect URLs must use
the appropriate configured environment.


============================================================
37. SECURITY AND PRIVACY
============================================================

Implement:

- HTTPS
- Secure cookies
- CSRF protection
- Input validation
- Output encoding
- Rate limiting
- Tenant isolation
- Role-based authorisation
- Permission checks
- Secure password management
- Secure secrets management
- Audit logging
- Protection against IDOR
- Secure webhook validation

Never store raw payment card information.

Never store Stripe secrets in source control.

Do not log passwords, authentication tokens,
sensitive health information or unnecessary PII.

Implement privacy-oriented features including:

- Customer data export
- Customer data deletion workflow
- Retention settings
- Communication preferences
- Privacy notices
- Auditable administrative actions

Apply relevant UK GDPR, EU GDPR and
electronic communications requirements.

Do not claim compliance merely because
basic features exist.

Keep medical and therapy appointment information
appropriately restricted.


============================================================
38. PERFORMANCE
============================================================

Optimise common appointment diary operations.

Use:

- Indexed date-range queries
- Tenant-scoped indexes
- Efficient stored procedures
- Pagination
- Appropriate caching
- Minimal result sets
- Async I/O

Avoid:

- Loading entire appointment histories
- Excessive database round trips
- N+1 query patterns
- Unbounded recurrence generation
- Unnecessary polling

Measure query performance before introducing
complex caching.

Ensure caching respects tenant boundaries.

Maintain correctness when multiple users book
concurrently.


============================================================
39. CODE QUALITY
============================================================

Follow these rules:

1. Use clear, maintainable C#.

2. Keep controllers thin.

3. Implement business workflows in services.

4. Use stored procedures exclusively for persistence.

5. Use strongly typed ViewModels and DTOs.

6. Avoid duplicated logic.

7. Keep JavaScript modular.

8. Use reusable Razor partials.

9. Use async/await for I/O.

10. Handle exceptions correctly.

11. Implement validation at appropriate layers.

12. Localise all user-facing strings.

13. Support all configured themes.

14. Test database concurrency.

15. Respect tenant isolation.

16. Avoid unnecessary third-party dependencies.

17. Do not create placeholder functionality.

18. Do not fabricate test results.

19. Do not hide unfinished work.

20. Keep the solution buildable.


============================================================
40. AUTOMATED TESTING
============================================================

Implement unit, integration, architecture and
end-to-end tests.

UNIT TESTS:

- Duration calculations
- Booking rules
- Recurrence
- Time-zone conversion
- Group capacity
- Entitlements
- SMS segment estimation
- SMS thresholds
- Template validation

INTEGRATION TESTS:

- Stored procedure execution
- Customer CRUD
- Staff CRUD
- Appointment CRUD
- Resource allocation
- Tenant isolation
- Concurrent bookings
- Subscription usage
- SMS wallet operations

STRIPE TESTS:

- Subscription checkout
- Payment success
- Payment failure
- Webhook verification
- Idempotency
- Upgrades
- Downgrades
- SMS credit purchases
- Refunds
- Automatic top-up

SMS TESTS:

- Single segment
- Multiple segments
- Unicode
- French text
- Insufficient balance
- Concurrent credit consumption
- Low-balance alerts
- Duplicate submission
- Delivery failures

UI TESTS:

- Registration
- Onboarding
- Appointment creation
- Rescheduling
- Cancellation
- Public booking
- Theme switching
- Language switching
- Subscription upgrades
- Buying SMS credits

ARCHITECTURE TESTS:

- No inline SQL in runtime application code.
- All database calls use stored procedures.
- No Entity Framework persistence.
- Database naming conventions are followed.
- Booking engine contains no industry-specific logic.
- Subscription plan names do not occur in booking logic.
- SMS subsystem does not modify booking engine logic.
- Tenant isolation remains enforced.

Use real SQL Server test infrastructure for
database integration tests where practical.

Do not substitute mocked tests for all
database-concurrency verification.

Tests must execute successfully before
a phase is marked complete.


============================================================
41. MANDATORY PHASED DEVELOPMENT WORKFLOW
============================================================

Develop Booker sequentially.

Do not attempt every feature simultaneously.

Each phase must have:

- Clearly defined scope
- Working implementation
- Database scripts
- Tests
- Documentation
- Verified build

At the beginning of every phase:

1. Read architecture documentation.
2. Read PROGRESS.md.
3. Review current implementation.
4. Identify dependencies.
5. Define implementation steps.
6. Define acceptance criteria.

At the end of every phase:

1. Build the solution.
2. Execute relevant tests.
3. Correct failures.
4. Review architectural compliance.
5. Update documentation.
6. Record completed work.
7. Record outstanding work.
8. Commit verified changes where Git is available.

Do not mark incomplete work as complete.


============================================================
PHASE 0: ARCHITECTURE
============================================================

Create architecture documentation.

Define:

- Solution structure
- SQL Server schema
- Stored procedure conventions
- Generic ADO.NET executor
- Custom Identity stores
- Tenant isolation
- Generic booking engine
- Diary template schema
- Subscription entitlements
- Stripe integration boundaries
- SMS credit wallet
- Localisation
- Themes
- Testing strategy

Produce:

ARCHITECTURE.md
DATABASE.md
TEMPLATE_SCHEMA.md
DEVELOPMENT_PLAN.md

CRITICAL ACCEPTANCE TEST:

Demonstrate in the architecture how a new industry
will be added without modifying the booking engine.


============================================================
PHASE 1: FOUNDATION
============================================================

Implement:

- ASP.NET Core MVC solution
- Shared layout
- Bootstrap
- Light/dark/system themes
- English/French localisation
- ADO.NET executor
- Core SQL tables
- Custom Identity stores
- Authentication
- Tenant registration
- Tenant switching

ACCEPTANCE:

A user can register, create a business, log in,
switch language and switch theme.

All database access uses stored procedures.

Two businesses have isolated data.


============================================================
PHASE 2: TEMPLATE CONFIGURATION
============================================================

Implement:

- Industry definitions
- Diary template schema
- Template validation
- Feature definitions
- Terminology
- Template versioning
- Business overrides
- Template loader

ACCEPTANCE:

Two different templates can be loaded
without modifying generic application logic.


============================================================
PHASE 3: CORE BUSINESS MANAGEMENT
============================================================

Implement:

- Customers
- Staff
- Services
- Resources
- Locations
- Working hours
- Holidays
- Time off

ACCEPTANCE:

A salon and a driving instructor use the same
management components with different terminology.


============================================================
PHASE 4: GENERIC BOOKING ENGINE
============================================================

Implement:

- Appointment creation
- Appointment editing
- Cancellation
- Availability
- Conflict detection
- Resource allocation
- Booking statuses
- Transactional persistence

ACCEPTANCE:

Multiple industry configurations use the same engine.

Concurrent conflicting bookings cannot both succeed.

FREEZE CORE ENGINE ARCHITECTURE AFTER THIS PHASE.

Subsequent changes must be documented and justified.


============================================================
PHASE 5: UNIVERSAL DIARY INTERFACE
============================================================

Implement:

- Day view
- Week view
- Month view
- Staff columns
- Resource columns
- Appointment editor
- Drag/drop
- Resize
- Filters
- Date navigation

ACCEPTANCE:

Switching industry templates changes diary
presentation without duplicating diary code.


============================================================
PHASE 6: ADVANCED BOOKING
============================================================

Implement:

- Recurrence
- Group bookings
- Capacity limits
- Waiting lists
- Multiple services
- Session packages
- Travel buffers
- Resource combinations

ACCEPTANCE:

Capabilities can be enabled or disabled
through configuration.


============================================================
PHASE 7: INDUSTRY CATALOGUE
============================================================

Configure all 12 industry templates.

Implement default:

- Diary layouts
- Terminology
- Services
- Resources
- Booking settings
- Fields
- Translations

ACCEPTANCE:

All 12 industries operate through the same engine.

No new industry-specific appointment code.


============================================================
PHASE 8: PUBLIC ONLINE BOOKING
============================================================

Implement:

- Public booking pages
- Availability search
- Service selection
- Customer submission
- Booking confirmation
- Cancellation rules
- Temporary paid-booking reservations

ACCEPTANCE:

Customers can book appointments for different
industries using the same backend services.


============================================================
PHASE 9: SUBSCRIPTION ENTITLEMENTS
============================================================

Implement:

- Free plan
- Standard plan
- Professional plan
- Feature limits
- Usage tracking
- Upgrade prompts
- Subscription state management

ACCEPTANCE:

Plan restrictions are enforced server-side.

The booking engine does not contain
subscription-specific branches.


============================================================
PHASE 10: STRIPE COMMERCE
============================================================

Implement:

- Stripe Billing
- Stripe Checkout
- Customer Portal
- Subscription upgrades/downgrades
- Webhooks
- Stripe Connect
- Appointment deposits
- Full customer payments
- Refund handling

ACCEPTANCE:

Payments operate correctly in Stripe test mode.

Webhook duplication does not duplicate transactions.

Paid bookings do not confirm without verified payment.


============================================================
PHASE 11: SMS CREDIT WALLET
============================================================

Implement:

- SMS packages
- Quantity discounts
- Stripe credit purchases
- Wallet ledger
- Credit reservations
- Credit consumption
- Credit transaction history

ACCEPTANCE:

Credits are only added after verified payment.

Credits cannot be double-counted or overspent.


============================================================
PHASE 12: SMS REMINDERS
============================================================

Implement:

- SMS provider
- Message templates
- Appointment scheduling
- English/French reminders
- SMS segmentation
- Delivery callbacks
- Low-balance alerts
- Optional automatic top-up

ACCEPTANCE:

Businesses on all three plans can buy credits
and send transactional reminders.

Failed or duplicate operations preserve
correct wallet balances.


============================================================
PHASE 13: DASHBOARDS AND ADMINISTRATION
============================================================

Implement:

- Business dashboard
- Platform administration
- Pricing administration
- Template administration
- Subscription reporting
- SMS reporting
- Webhook monitoring
- Audit history

ACCEPTANCE:

Administrators can manage configurable pricing,
templates and entitlements without changing code,
provided the relevant generic capabilities exist.


============================================================
PHASE 14: NEW INDUSTRY ACCEPTANCE TEST
============================================================

THIS PHASE IS MANDATORY.

Create a new industry not included in
the original industry catalogue.

TEST INDUSTRY:

Private Music Rehearsal Rooms

REQUIREMENTS:

- Customers book rehearsal rooms.
- Rooms have different capacities.
- Rooms have different prices.
- Bookings have configurable durations.
- Staff allocation is optional.
- Setup/cleanup buffers are supported.
- Recurring bookings are supported.
- Room conflicts are prevented.
- Online booking is supported.
- English/French terminology is supported.
- Light/dark themes work.

The industry MUST be implemented using only:

- Industry definition
- Template configuration
- Existing capabilities
- Custom field configuration
- Translations
- Seed data

DO NOT MODIFY:

- Booking engine
- Appointment controllers
- Appointment CRUD services
- Availability engine
- Conflict detection
- Generic appointment stored procedures
- Generic diary JavaScript
- Generic appointment database schema

If a core modification is necessary,
the architectural test has FAILED.

Identify the missing generic capability.

Implement a properly reusable extension.

Repeat the test after freezing the revised engine.

The final industry addition must involve
no booking engine modifications.

Document every file changed during this test.


============================================================
PHASE 15: SECURITY AND PRODUCTION READINESS
============================================================

Perform:

- Security review
- Tenant isolation testing
- Database permission review
- SQL performance review
- Concurrent booking load tests
- Stripe reconciliation tests
- SMS wallet reconciliation tests
- Accessibility review
- Mobile testing
- Theme testing
- Translation review
- Error handling review
- Deployment verification

Prepare production configuration.

Do not claim production readiness until
the relevant acceptance tests pass.


============================================================
42. CORE ENGINE CHANGE CONTROL
============================================================

After Phase 4:

Treat the booking engine as a stable component.

When a later phase requires changes:

1. Explain the missing generic capability.
2. Explain why configuration is insufficient.
3. Design a reusable solution.
4. Implement generic tests.
5. Test all existing industry templates.
6. Record the architectural decision.
7. Review all modified booking-engine files.

Never add industry-specific conditions
as a shortcut.

Every future industry must use the same
generic appointment services and procedures.


============================================================
43. DATABASE CHANGE CONTROL
============================================================

Every database change must include:

- SQL deployment script
- Object naming compliance
- Stored procedure updates
- Appropriate indexes
- Appropriate constraints
- Repository integration
- Tests
- Documentation

Never create application runtime SQL.

Never implement schema changes inside web requests.

Use a separate deployment identity.

Keep source-controlled database versions.

Ensure migration failures are detectable.

Document rollback or recovery procedures.


============================================================
44. DEVELOPMENT PROGRESS TRACKING
============================================================

Maintain:

/docs/PROGRESS.md
/docs/ARCHITECTURE.md
/docs/DECISIONS.md
/docs/TEST_RESULTS.md

PROGRESS.md must contain:

- Current phase
- Completed requirements
- Outstanding requirements
- Known issues
- Build status
- Next action

TEST_RESULTS.md must contain:

- Test command
- Execution date
- Result
- Failures
- Relevant environment details

DECISIONS.md must contain:

- Architectural decision
- Reason
- Alternatives considered
- Consequences

Do not fabricate test results.

Do not claim compilation succeeded unless
the build command actually succeeded.


============================================================
45. PHASE COMPLETION REPORT
============================================================

At the end of each phase, report:

PHASE:
[Phase number and name]

STATUS:
Complete / Incomplete / Blocked

IMPLEMENTED:
[List]

DATABASE OBJECTS CREATED:
[List]

FILES CREATED OR MODIFIED:
[List]

TESTS EXECUTED:
[List]

BUILD RESULT:
[Actual result]

ARCHITECTURAL COMPLIANCE:
[Pass/Fail]

STORED PROCEDURE COMPLIANCE:
[Pass/Fail]

TENANT ISOLATION:
[Pass/Fail]

THEME COMPLIANCE:
[Pass/Fail]

LOCALISATION COMPLIANCE:
[Pass/Fail]

INDUSTRY INDEPENDENCE:
[Pass/Fail]

KNOWN ISSUES:
[List]

NEXT PHASE:
[Name]

Do not mark a phase complete while
mandatory acceptance criteria remain unmet.


============================================================
46. FINAL DEFINITION OF DONE
============================================================

Booker is complete only when:

- Solution builds.
- Database deployment works.
- Identity authentication works.
- Tenant isolation works.
- All data persistence uses stored procedures.
- No inline SQL exists in runtime C#.
- Database naming conventions are enforced.
- Businesses can register.
- All 12 templates work.
- Generic booking engine works.
- Appointment conflicts are prevented.
- Day/week/month diaries work.
- Appointment drag/drop works.
- Public online booking works.
- Three subscription tiers work.
- Free registration requires no card.
- Stripe Billing works.
- Stripe Connect works.
- Appointment deposits work.
- Prepaid SMS credits work.
- SMS quantity discounts work.
- Low-balance alerts work.
- Automatic top-up works.
- English localisation is complete.
- French localisation is complete.
- Light theme works.
- Dark theme works.
- System theme works.
- Mobile layouts work.
- Automated tests pass.
- New industry acceptance test passes.
- Deployment documentation is complete.

Do not claim completeness if any of these
requirements remain unimplemented.


============================================================
47. FINAL ARCHITECTURAL RULES
============================================================

THE INDUSTRY DEFINES:

- Diary configuration
- Terminology
- Required resources
- Default fields
- Default booking behaviour

THE SUBSCRIPTION DEFINES:

- Enabled features
- Usage limits
- Staff limits
- Location limits
- Reporting access

THE BOOKING ENGINE DEFINES:

- Availability
- Appointment operations
- Scheduling constraints
- Conflict prevention
- Resource allocation

STRIPE DEFINES:

- Subscription billing
- Customer payments
- SMS credit purchases
- Payment status

THE SMS WALLET DEFINES:

- Purchased credits
- Reserved credits
- Consumed credits
- Available balance
- Credit transaction history

SQL SERVER DEFINES:

- Persistent data
- Database constraints
- Atomic database operations
- Tenant data integrity

ADO.NET DEFINES:

- Stored procedure execution
- Parameter mapping
- Result mapping
- Database connection management

These responsibilities must remain separate.

Do not introduce unnecessary coupling.


============================================================
48. FINAL NON-NEGOTIABLE REQUIREMENTS
============================================================

BOOKER MUST HAVE:

ONE GENERIC BOOKING ENGINE.

TWELVE INITIAL INDUSTRY TEMPLATES.

CONFIGURATION-ONLY NEW INDUSTRY ADDITION.

FIVE CONFIGURABLE DIARY BEHAVIOURS.

THREE SUBSCRIPTION TIERS.

A GENUINELY USEFUL FREE PLAN.

STRIPE-ONLY PAYMENTS.

PREPAID SMS CREDITS WITH QUANTITY DISCOUNTS.

AUTOMATIC SMS LOW-BALANCE NOTIFICATIONS.

ENGLISH AND FRENCH.

LIGHT, DARK AND SYSTEM THEMES.

STRICT MULTI-TENANT ISOLATION.

SQL SERVER STORED PROCEDURES EXCLUSIVELY.

KB_ TABLE PREFIX.

KB_SP_ STORED PROCEDURE PREFIX.

KB_FN_ FUNCTION PREFIX.

NO INLINE SQL IN C#.

NO ENTITY FRAMEWORK PERSISTENCE.

PRODUCTION DOMAIN:
https://www.keybooker.com


============================================================
49. EXECUTION INSTRUCTIONS
============================================================

IMPORTANT:

This is the authoritative Booker project specification.

Before beginning:

1. Inspect the existing repository.
2. Check installed SDKs and tooling.
3. Confirm supported package versions.
4. Review existing code before replacing anything.
5. Create documentation.
6. Prepare the phased development plan.

If the repository is empty, initialise the solution.

If the project already exists, preserve working code
where it complies with this specification.

Begin with Phase 0.

Produce the architecture documentation.

Then implement Phase 1.

Continue through the phases in dependency order.

Build and test each completed phase.

Maintain PROGRESS.md.

Use Git commits at stable, verified milestones.

Do not commit credentials or secrets.

Do not skip architectural tests.

Do not replace stored procedures with inline SQL.

Do not create industry-specific booking implementations.

Do not abandon localisation or theme requirements
during later development phases.

When resuming work, read PROGRESS.md first.

If execution is interrupted, leave the repository
in a consistent state and record what remains.

Do not fabricate results.

Do not repeatedly ask for confirmation when the
specification already provides sufficient direction.

Make sensible implementation decisions consistent
with these requirements.

BEGIN PHASE 0: ARCHITECTURE AND PROJECT FOUNDATION.

################################################################
# END OF BOOKER MASTER SPECIFICATION
################################################################