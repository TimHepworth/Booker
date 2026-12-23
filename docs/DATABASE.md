# Booker Database Design

| | |
|---|---|
| Document status | Phase 0 deliverable, awaiting review |
| Database | `Booker` on Microsoft SQL Server 2022+ (compatibility level 160). The scripts also run at compatibility level 130 or above on SQL Server 2019+ (the UTF-8 collation needs 2019), and must not use features that need level 160 |
| Related | [ARCHITECTURE.md](ARCHITECTURE.md) §5, [TEMPLATE_SCHEMA.md](TEMPLATE_SCHEMA.md), [SMS.md](SMS.md), [PRICING.md](PRICING.md) |

This document defines the database conventions, the logical schema, the stored-procedure
catalogue and the database security and deployment model. Column lists show the important
columns; audit columns (section 2.5) are implied on every mutable table. Exact DDL is written in
the phase that introduces each table (see [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md)).

---

## 1. Non-negotiable rules

1. All runtime database access is through stored procedures named `dbo.KB_SP_<Entity>_<Action>`.
2. No SQL text in runtime C#. The executor only accepts `StoredProcedure` values (ARCHITECTURE §5.1).
3. Tables are prefixed `KB_`, procedures `KB_SP_`, scalar and table-valued functions `KB_FN_`.
4. No industry-specific objects. `KB_SP_Appointment_Create` serves every industry.
   Names such as `KB_SP_Hairdresser_*` are forbidden and checked by architecture tests.
5. Data-changing operations are procedures, never functions.
6. **No dynamic SQL** inside procedures (`sp_executesql`, `EXEC(@sql)`). It breaks ownership
   chaining and the permission model (ADR-010). Optional filters use
   `(@Param IS NULL OR Column = @Param)` with `OPTION (RECOMPILE)` where plans would otherwise
   suffer.
7. Every database change is a version-controlled SQL file in `/database`, applied by
   `tools/Booker.DbMigrate` under the deployment identity (§9, ADR-005).

---

## 2. Conventions

### 2.1 Object naming

| Object | Pattern | Example |
|---|---|---|
| Table | `KB_<PluralNoun>` | `KB_Appointments` |
| Stored procedure | `KB_SP_<Entity>_<Action>` | `KB_SP_Appointment_Create` |
| Function | `KB_FN_<Name>` | `KB_FN_IntervalsOverlap` |
| Table type | `KB_TT_<Name>` | `KB_TT_IdList`, `KB_TT_AllocationRequest` (ADR-013) |
| Primary key | `PK_<Table>` | `PK_KB_Appointments` |
| Foreign key | `FK_<Table>_<RefTable>[_<Role>]` | `FK_KB_AppointmentStaff_KB_Staff` |
| Unique | `UQ_<Table>_<Columns>` | `UQ_KB_Tenants_Slug` |
| Check | `CK_<Table>_<Rule>` | `CK_KB_SmsWallets_AvailableNonNegative` |
| Default | `DF_<Table>_<Column>` | `DF_KB_Appointments_CreatedUtc` |
| Index | `IX_<Table>_<Columns>` | `IX_KB_AppointmentStaff_Tenant_Staff_Block` |
| Database role | `kb_<purpose>` | `kb_app_executor` |

Entity names in procedures are singular PascalCase (`Customer`, `AppointmentAttendee`,
`SmsWallet`). Standard actions: `Get`, `GetByPublicId`, `List`, `Search`, `Create`, `Update`,
`Delete`, `Archive`, plus domain verbs (`Cancel`, `Reschedule`, `Reserve`, `Consume`,
`Release`, `Publish`, `Import`).

### 2.2 Keys

* Surrogate keys: `<Entity>Id BIGINT IDENTITY` (reference tables use `INT` or `SMALLINT`).
  `TenantId` is `INT`.
* Entities exposed in URLs or JSON also have `PublicId UNIQUEIDENTIFIER NOT NULL
  DEFAULT NEWSEQUENTIALID()` with a unique index. Internal ids are never accepted from the
  browser without a tenant-scoped lookup, and public pages only see `PublicId`s (ADR-012).
* **Tenant-aware composite keys** (spec §9): every tenant-owned table has
  `UNIQUE (TenantId, <Entity>Id)`, and child tables reference parents with **composite foreign
  keys** `(TenantId, ParentId) → Parent(TenantId, ParentId)`. A row in tenant A cannot reference
  a row in tenant B, whatever the application does.

```sql
-- illustrative
CREATE TABLE dbo.KB_AppointmentStaff (
    TenantId          INT       NOT NULL,
    AppointmentStaffId BIGINT   IDENTITY NOT NULL,
    AppointmentId     BIGINT    NOT NULL,
    StaffId           BIGINT    NOT NULL,
    BlockStartUtc     DATETIME2(0) NOT NULL,
    BlockEndUtc       DATETIME2(0) NOT NULL,
    IsActive          BIT       NOT NULL,
    HoldExpiresUtc    DATETIME2(0) NULL,
    CONSTRAINT PK_KB_AppointmentStaff PRIMARY KEY (AppointmentStaffId),
    CONSTRAINT FK_KB_AppointmentStaff_KB_Appointments
        FOREIGN KEY (TenantId, AppointmentId) REFERENCES dbo.KB_Appointments (TenantId, AppointmentId),
    CONSTRAINT FK_KB_AppointmentStaff_KB_Staff
        FOREIGN KEY (TenantId, StaffId) REFERENCES dbo.KB_Staff (TenantId, StaffId),
    CONSTRAINT CK_KB_AppointmentStaff_Interval CHECK (BlockEndUtc > BlockStartUtc)
);
```

### 2.3 Data types

| Kind | Type |
|---|---|
| Instants | `DATETIME2(0)` UTC, column suffix `Utc` |
| Local wall-clock time | `TIME(0)`, plus an IANA zone id on the owning row |
| Local dates | `DATE` |
| Time-zone id | `VARCHAR(64)` (IANA, e.g. `Europe/London`) |
| Money | `DECIMAL(19,4)` amount + `CHAR(3)` ISO 4217 currency in an adjacent column |
| Stripe minor units | `BIGINT` where Stripe semantics are stored verbatim |
| Culture | `VARCHAR(10)` (e.g. `en-GB`, `fr-FR`) |
| Text | `NVARCHAR(n)` with explicit lengths; `NVARCHAR(MAX)` only for templates/notes |
| Codes (stable identifiers) | `VARCHAR(64)`, `[A-Za-z0-9.]+`, case-sensitive by convention |
| Concurrency token | `RowVersion ROWVERSION` on editable aggregates |
| Durations | `INT` minutes, suffix `Minutes` |
| Credits | `INT` |

### 2.4 Stored procedure template

```sql
CREATE OR ALTER PROCEDURE dbo.KB_SP_Customer_Update
    @TenantId          INT,
    @ActorUserId       BIGINT,
    @CustomerId        BIGINT,
    @ExpectedRowVersion BINARY(8),
    @DisplayName       NVARCHAR(200),
    -- ...
AS
/*  Purpose : Update a customer's core details.
    Tenancy : Tenant-scoped. Raises 50404 if the customer is not in @TenantId.
    Errors  : 50404 NotFound, 50409 ConcurrencyConflict
    Result  : One row: CustomerId, RowVersion
*/
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRY
        BEGIN TRAN;

        UPDATE dbo.KB_Customers
           SET DisplayName = @DisplayName, ModifiedUtc = SYSUTCDATETIME(), ModifiedByUserId = @ActorUserId
         WHERE TenantId = @TenantId AND CustomerId = @CustomerId AND RowVersion = @ExpectedRowVersion;

        IF @@ROWCOUNT = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM dbo.KB_Customers WHERE TenantId = @TenantId AND CustomerId = @CustomerId)
                THROW 50404, N'Customer not found.', 1;
            THROW 50409, N'Customer was modified by another user.', 1;
        END

        SELECT CustomerId, RowVersion FROM dbo.KB_Customers
         WHERE TenantId = @TenantId AND CustomerId = @CustomerId;

        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END
```

Rules:

* `SET NOCOUNT ON; SET XACT_ABORT ON;` always. `TRY/CATCH` with `THROW` (never `RAISERROR`
  without rethrow, never swallowed).
* Tenant-scoped procedures take `@TenantId INT` first and `@ActorUserId BIGINT` second (NULL
  only for system jobs and public bookings, where `@ActorKind` records the source).
* No `SELECT *`. Explicit column lists in a stable order; C# maps by name.
* List procedures take `@PageNumber`, `@PageSize` (capped at 200 inside the procedure) and
  return `TotalCount` as a second result set or column.
* Updates of editable aggregates require `@ExpectedRowVersion`.
* Default isolation is `READ COMMITTED` with `READ_COMMITTED_SNAPSHOT ON` at database level, so
  reads don't block writers. Writers that protect capacity or balances take explicit
  `UPDLOCK` / `HOLDLOCK` hints as documented per procedure.
* Each procedure has a header comment (purpose, tenancy, errors, result shape).

### 2.5 Standard columns

| Column | On | Notes |
|---|---|---|
| `TenantId` | Every tenant-owned table | Leading column of most indexes |
| `CreatedUtc`, `CreatedByUserId` | Mutable tables | Default `SYSUTCDATETIME()` |
| `ModifiedUtc`, `ModifiedByUserId` | Mutable tables | Set by procedures |
| `RowVersion` | Editable aggregates | Optimistic concurrency |
| `IsArchived` / `ArchivedUtc` | Business records | Soft archive; history is preserved |

Hard deletes are limited to drafts, join rows and privacy-deletion workflows (which anonymise
rather than delete when financial or audit records depend on the row).

---

## 3. Tenant isolation in the database

1. Every tenant-owned table carries `TenantId` and `UNIQUE (TenantId, Id)`.
2. Every relationship between tenant-owned tables is a composite FK including `TenantId`.
3. Every tenant-scoped procedure filters by `@TenantId` on every table access, including
   joins and existence checks.
4. Procedures validate that every id parameter belongs to `@TenantId` before writing, and raise
   `50403` (or `50404` where existence must not be revealed).
5. Table-valued parameters are always joined back to tenant tables with `TenantId = @TenantId`.
6. Indexes lead with `TenantId` so tenant filters are cheap.
7. Platform-level tables (plans, capabilities, categories, published templates, SMS packages)
   have no `TenantId` and are read through dedicated procedures. Only `KB_SP_Admin_*`
   procedures, used by platform administrators, write to them.
8. The integration suite contains cross-tenant attack tests for each aggregate (spec §9).

Row-Level Security is deferred as an optional additional layer (ADR-007).

---

## 4. Logical schema

The specification's §31 list was used as the starting point and refined. Changes are listed in
section 4.12.

### 4.1 Tenancy, identity and security

| Table | Key columns | Notes |
|---|---|---|
| `KB_Tenants` | TenantId, PublicId, Slug (unique), LegalName, DisplayName, BusinessCategoryId, IndustryId, TemplateVersionId, TimeZoneId, DefaultCulture, CurrencyCode, Status, OnboardingStep, CreatedUtc | `Slug` used by `/book/{slug}` |
| `KB_TenantSettings` | TenantId, SettingKey, ValueType, ValueText/ValueInt/ValueBit/ValueDecimal | Typed key/value for non-template settings (booking notice, branding, privacy text). Keys are registered in `KB_SettingDefinitions` |
| `KB_SettingDefinitions` | SettingKey, ValueType, DefaultValue, Validation | Platform catalogue of allowed tenant settings |
| `KB_Users` | UserId, PublicId, UserName, NormalizedUserName (unique), Email, NormalizedEmail (unique), EmailConfirmed, PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumber, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEndUtc, LockoutEnabled, AccessFailedCount, AuthenticatorKey (encrypted), DisplayName | Identity user (platform-wide) |
| `KB_UserClaims` | UserClaimId, UserId, ClaimType, ClaimValue | Identity |
| `KB_UserLogins` | LoginProvider, ProviderKey, UserId, ProviderDisplayName | External logins (disabled initially) |
| `KB_UserTokens` | UserId, LoginProvider, Name, Value | Includes 2FA recovery codes |
| `KB_PlatformRoles` | RoleId, Name, NormalizedName, ConcurrencyStamp | `PlatformAdministrator` |
| `KB_UserPlatformRoles` | UserId, RoleId | |
| `KB_PlatformRoleClaims` | RoleClaimId, RoleId, ClaimType, ClaimValue | |
| `KB_Roles` | RoleId, Code | Tenant roles: BusinessOwner, BusinessManager, Receptionist, StaffMember, ReadOnly |
| `KB_Permissions` | PermissionId, Code, Area | e.g. `Appointments.Manage` |
| `KB_RolePermissions` | RoleId, PermissionId, TenantId NULL | NULL = platform default; tenant rows = customised (Advanced permissions) |
| `KB_TenantUsers` | TenantId, TenantUserId, UserId, RoleId, StaffId NULL, Status, InvitedUtc, JoinedUtc | A user may belong to many tenants. `StaffId` links a login to a staff diary |
| `KB_TenantInvitations` | TenantId, InvitationId, Email, RoleId, TokenHash, ExpiresUtc, AcceptedUtc | |
| `KB_UserPreferences` | UserId, PreferredCulture, PreferredTheme, LastTenantId | Spec §19, §20 |
| `KB_DataProtectionKeys` | KeyId, FriendlyName, Xml, CreatedUtc | ASP.NET Core data protection key ring |
| `KB_AuditLogs` | AuditLogId, TenantId NULL, ActorUserId, ActorKind, Action, EntityType, EntityId, DetailsJson, IpHash, CreatedUtc | Append-only |

### 4.2 Configuration and templates

See [TEMPLATE_SCHEMA.md](TEMPLATE_SCHEMA.md) for semantics.

| Table | Key columns | Notes |
|---|---|---|
| `KB_BusinessCategories` | BusinessCategoryId, Code, SortOrder, IsActive | The 12 categories |
| `KB_Industries` | IndustryId, Code, BusinessCategoryId, DefaultTemplateId, SortOrder, IsActive | e.g. `Barbers`, `MusicRehearsalRooms`. Names come from terminology/translations |
| `KB_Capabilities` | CapabilityId, Code, ParameterSchemaVersion, ParameterSchemaJson, IsActive | Generic engine capabilities (seeded from code) |
| `KB_CapabilityFeatureRequirements` | CapabilityId, FeatureKey | Which entitlement a capability needs |
| `KB_DiaryTemplates` | TemplateId, Code (stable, unique), BusinessCategoryId, CurrentPublishedVersionId | |
| `KB_DiaryTemplateVersions` | TemplateVersionId, TemplateId, VersionNumber, SchemaVersion, Status (Draft/Published/Retired), DefaultDiaryView, DiaryColumnType, DefaultDurationMinutes, SlotIntervalMinutes, PublicBookingStepsJson, DisplayConfigJson, SourceJson, SourceHash, PublishedUtc, PublishedByUserId | Published rows are immutable (enforced by procedures and an `INSTEAD OF UPDATE` guard trigger for Status = Published) |
| `KB_DiaryTemplateFeatures` | TemplateVersionId, CapabilityId, IsEnabled, ParametersJson, IsOverridable | Validated against the capability's parameter schema at import |
| `KB_TemplateDefaultServices` | TemplateVersionId, ServiceKey, DurationMinutes, PriceAmount NULL, PreparationMinutes, CleanupMinutes, SortOrder | Copied into tenant `KB_Services` during onboarding |
| `KB_TemplateDefaultResourceTypes` | TemplateVersionId, ResourceTypeKey, DefaultCapacity | |
| `KB_TemplateFieldDefinitions` | TemplateVersionId, FieldKey, EntityType, DataType, IsRequired, ValidationJson, SortOrder | Copied into tenant custom field definitions |
| `KB_TemplateStatuses` | TemplateVersionId, StatusCode, BaseStatusCode, ColourKey, SortOrder | Sub-statuses (job stages) |
| `KB_IndustryTerminology` | TerminologyId, Scope (Template/Industry/Tenant), ScopeId, TermKey, Culture, Singular, Plural | Translated terminology, stored separately (spec §13) |
| `KB_Translations` | Scope, ScopeId, TextKey, Culture, Value | Translated names/descriptions of categories, industries, template default services, fields |
| `KB_BusinessFeatureOverrides` | TenantId, CapabilityId, IsEnabled, ParametersJson, ModifiedUtc | Only where the template marks the capability overridable |
| `KB_CustomFieldDefinitions` | TenantId, CustomFieldDefinitionId, FieldKey, EntityType, DataType, IsRequired, IsActive, ValidationJson, SortOrder | Seeded from template, editable by the business |
| `KB_CustomFieldOptions` | TenantId, CustomFieldOptionId, CustomFieldDefinitionId, OptionKey, SortOrder | For choice fields |
| `KB_CustomFieldValues` | TenantId, CustomFieldValueId, CustomFieldDefinitionId, EntityType, EntityId, ValueText, ValueNumber, ValueDate, ValueBit, CustomFieldOptionId | Typed value columns, unique per definition and entity |

`ParametersJson` holds a capability's parameters, which are validated against that
capability's versioned schema on import and on override. This is bounded, schema-checked JSON,
not an arbitrary property bag (spec §13).

### 4.3 Locations

| Table | Key columns | Notes |
|---|---|---|
| `KB_Locations` | TenantId, LocationId, PublicId, Name, AddressId, TimeZoneId, IsActive | Business premises |
| `KB_Addresses` | TenantId, AddressId, Line1, Line2, City, Region, PostalCode, CountryCode, Latitude, Longitude | Shared by locations, customers and on-site appointments |
| `KB_LocationWorkingHours` | TenantId, LocationId, DayOfWeek, OpensLocal, ClosesLocal, EffectiveFrom, EffectiveTo | Multiple rows per day allowed (split hours) |
| `KB_LocationClosures` | TenantId, LocationClosureId, LocationId, StartUtc, EndUtc, Reason | |
| `KB_ServiceAreas` | TenantId, ServiceAreaId, Name, PostalCodePrefixes | Mobile services (capability `ServiceAreas`) |

### 4.4 Staff

| Table | Key columns | Notes |
|---|---|---|
| `KB_Staff` | TenantId, StaffId, PublicId, DisplayName, Email, Phone, ColourKey, IsBookable, IsActive, SortOrder, RowVersion | Row is the **capacity lock target** for staff |
| `KB_StaffAvailability` | TenantId, StaffAvailabilityId, StaffId, LocationId NULL, DayOfWeek, StartLocal, EndLocal, EffectiveFrom, EffectiveTo, Kind (Working/Break) | Working hours and recurring breaks |
| `KB_StaffTimeOff` | TenantId, StaffTimeOffId, StaffId, StartUtc, EndUtc, Kind (Holiday/TimeOff/Sickness/Other), Note | |
| `KB_StaffServices` | TenantId, StaffId, ServiceId, DurationOverrideMinutes NULL, PriceOverride NULL | Which staff provide which services (replaces both `KB_StaffServices` and `KB_ServiceStaff` from the spec list) |
| `KB_StaffLocations` | TenantId, StaffId, LocationId | |
| `KB_StaffServiceAreas` | TenantId, StaffId, ServiceAreaId | Mobile workers |

### 4.5 Resources

| Table | Key columns | Notes |
|---|---|---|
| `KB_ResourceTypes` | TenantId, ResourceTypeId, TypeKey, IsPooled | e.g. Room, Chair, Bay, Studio, Equipment |
| `KB_Resources` | TenantId, ResourceId, PublicId, ResourceTypeId, LocationId, Name, Capacity, ColourKey, IsBookable, IsActive, SortOrder, RowVersion | Row is the **capacity lock target** for resources. `Capacity` = concurrent bookings for pooled resources or max attendees for spaces |
| `KB_ResourceAvailability` | TenantId, ResourceAvailabilityId, ResourceId, DayOfWeek, StartLocal, EndLocal, EffectiveFrom, EffectiveTo | Optional; defaults to location hours |
| `KB_ResourceClosures` | TenantId, ResourceClosureId, ResourceId, StartUtc, EndUtc, Reason | Maintenance, closures |

### 4.6 Customers

| Table | Key columns | Notes |
|---|---|---|
| `KB_Customers` | TenantId, CustomerId, PublicId, DisplayName, GivenName, FamilyName, Email, Phone, PreferredCulture, AddressId NULL, IsArchived, AnonymisedUtc NULL, RowVersion | |
| `KB_CustomerContacts` | TenantId, CustomerContactId, CustomerId, Kind (Email/Phone/Mobile), Value, IsPrimary | Additional contacts |
| `KB_CustomerNotes` | TenantId, CustomerNoteId, CustomerId, Body, IsConfidential, CreatedUtc, CreatedByUserId | Confidential notes are permission-restricted |
| `KB_CustomerPreferences` | TenantId, CustomerId, SmsReminders, EmailReminders, MarketingConsent (reserved, unused initially), ConsentUpdatedUtc | Communication preferences and suppression |
| `KB_ServiceRecipients` | TenantId, ServiceRecipientId, CustomerId, RecipientTypeKey, DisplayName, IsArchived | Pet, vehicle, property, student… Type names come from terminology. Details via custom fields |

### 4.7 Services

| Table | Key columns | Notes |
|---|---|---|
| `KB_ServiceCategories` | TenantId, ServiceCategoryId, Name, SortOrder | |
| `KB_Services` | TenantId, ServiceId, PublicId, ServiceCategoryId, Name, Description, DurationMinutes, MinDurationMinutes, MaxDurationMinutes, DurationStepMinutes, PricingMode (Fixed/PerHour/Free), PriceAmount, CurrencyCode, DepositMode (None/Fixed/Percent/Full), DepositValue, PreparationMinutes, CleanupMinutes, TravelMinutes, Capacity, IsOnlineBookable, IsActive, ColourKey, RowVersion | `Capacity > 1` makes it a group service |
| `KB_ServiceRequirements` | TenantId, ServiceRequirementId, ServiceId, Kind (Staff/Resource), ResourceTypeId NULL, Quantity, OffsetMinutes, DurationMinutes NULL, IsOptional | Generic requirement model (ARCHITECTURE §7.3). Replaces `KB_ServiceResources` for requirements |
| `KB_ServiceResources` | TenantId, ServiceId, ResourceId, PriceOverride NULL, DurationOverrideMinutes NULL | Which specific resources can satisfy a service, with optional per-resource pricing (needed for rehearsal rooms) |
| `KB_ServicePackages` | TenantId, ServicePackageId, Name, ServiceId, SessionCount, PriceAmount, CurrencyCode, ValidityDays NULL, IsActive | Session packages (Phase 6) |
| `KB_CustomerPackages` | TenantId, CustomerPackageId, CustomerId, ServicePackageId, SessionsTotal, SessionsUsed, PurchasedUtc, ExpiresUtc, AppointmentPaymentId NULL | Balance; usage recorded per attendee |

#### 4.3–4.7 as built in Phase 3 (migration `0004_Business_Management.sql`)

The tables above are the design. Phase 3 built 20 of them, with these differences:

* **Built:** `KB_Addresses`, `KB_Locations`, `KB_LocationWorkingHours`, `KB_LocationClosures`,
  `KB_Staff`, `KB_StaffAvailability`, `KB_StaffTimeOff`, `KB_StaffLocations`, `KB_StaffServices`,
  `KB_ResourceTypes`, `KB_Resources`, `KB_ResourceAvailability`, `KB_ResourceClosures`,
  `KB_ServiceCategories`, `KB_Services`, `KB_ServiceRequirements`, `KB_Customers`,
  `KB_CustomerContacts`, `KB_CustomerNotes`, `KB_ServiceRecipients`.
* **Deferred:** `KB_ServiceAreas`, `KB_StaffServiceAreas` (mobile services), `KB_ServiceResources`
  (per-resource prices), `KB_ServicePackages`, `KB_CustomerPackages` (Phase 6), and the
  `EffectiveFrom`/`EffectiveTo` columns on weekly hours (one current week per staff member,
  resource and location for now).
* **Location closures** are whole local dates (`StartDate`, `EndDate`), because a closed day is a
  calendar day where the location is. Staff time off and resource closures are stored in UTC and
  entered in the location's local time (ADR-036).
* **Customer preferences** are columns on `KB_Customers` (`SmsReminders`, `EmailReminders`,
  `PreferencesUpdatedUtc`) rather than a separate table (ADR-035). Archiving sets `ArchivedUtc`.
* **Resource types** carry `Name`, `IsPooled` and `DefaultCapacity`; applying an industry copies the
  template's resource types (`KB_SP_Tenant_ApplyTemplate`).
* **Services** keep `SourceServiceKey` when created from a template default, and requirements are
  numbered by `Ordinal`. `KB_StaffServices` has no override columns yet.
* **Customer history** reads `KB_AuditLogs`; index `IX_KB_AuditLogs_Tenant_Entity` was added (ADR-037).
* Table types `KB_TT_WeeklyInterval` and `KB_TT_ServiceRequirement` replace a whole week or a whole
  requirement list in one call.

### 4.8 Appointments

| Table | Key columns | Notes |
|---|---|---|
| `KB_AppointmentStatuses` | StatusCode, BlocksCapacity, IsTerminal, IsCancellation, CountsAsAttended, IsSystem, SortOrder | Platform statuses (ARCHITECTURE §7.5) |
| `KB_AppointmentStatusTransitions` | FromStatusCode, ToStatusCode | Allowed transitions |
| `KB_Appointments` | TenantId, AppointmentId, PublicId, LocationId NULL, AddressId NULL, StartUtc, EndUtc, TimeZoneId, StatusCode, SubStatusCode NULL, Capacity, Title NULL, PriceAmount, CurrencyCode, DepositAmount, PaymentState, HoldExpiresUtc NULL, RecurrenceRuleId NULL, RecurrenceIndex NULL, Source (Staff/Public/Recurrence/Api), BookingReference, OnlineMeetingUrl NULL, InternalNotes NULL, IsConfidential, CreatedUtc, RowVersion | Snapshot of price/duration/buffers at booking time. `BookingReference` is short, human-friendly, unique per tenant |
| `KB_AppointmentServices` | TenantId, AppointmentServiceId, AppointmentId, ServiceId, SequenceNo, StartOffsetMinutes, DurationMinutes, PreparationMinutes, CleanupMinutes, PriceAmount | Multiple services per appointment |
| `KB_AppointmentStaff` | TenantId, AppointmentStaffId, AppointmentId, StaffId, AppointmentServiceId NULL, BlockStartUtc, BlockEndUtc, IsActive, HoldExpiresUtc NULL | **Allocation**; denormalised blocked interval including buffers (ADR-011) |
| `KB_AppointmentResources` | TenantId, AppointmentResourceId, AppointmentId, ResourceId, AppointmentServiceId NULL, Quantity, BlockStartUtc, BlockEndUtc, IsActive, HoldExpiresUtc NULL | **Allocation** |
| `KB_AppointmentAttendees` | TenantId, AppointmentAttendeeId, AppointmentId, CustomerId, ServiceRecipientId NULL, IsPrimary, AttendanceStatus, CustomerPackageId NULL, BookedUtc, CancelledUtc NULL | One row for one-to-one bookings, many for classes |
| `KB_AppointmentStatusHistory` | TenantId, AppointmentStatusHistoryId, AppointmentId, FromStatus, ToStatus, ChangedUtc, ChangedByUserId, Reason | |
| `KB_AppointmentRecurrenceRules` | TenantId, RecurrenceRuleId, Frequency (Daily/Weekly/Fortnightly/Monthly/Custom), Interval, WeekdayMask, DayOfMonth, WeekOfMonth, StartLocalDate, StartLocalTime, TimeZoneId, EndLocalDate NULL, OccurrenceCount NULL, MaterialisedUntilLocalDate, TemplateAppointmentId, IsActive | Rules stored separately from occurrences |
| `KB_AppointmentRecurrenceExceptions` | TenantId, RecurrenceExceptionId, RecurrenceRuleId, OriginalLocalDate, Kind (Skipped/Moved/Cancelled), ReplacementAppointmentId NULL | |
| `KB_AppointmentLinks` | TenantId, FromAppointmentId, ToAppointmentId, LinkKind (FollowUp/Collection/Series) | Capability `LinkedAppointments` |
| `KB_AppointmentAuditHistory` | TenantId, AppointmentAuditId, AppointmentId, Action, ChangesJson, ActorUserId, ActorKind, CreatedUtc | Append-only |
| `KB_WaitingListEntries` | TenantId, WaitingListEntryId, AppointmentId NULL, ServiceId NULL, CustomerId, PreferredFromUtc, PreferredToUtc, Status, CreatedUtc, OfferedUtc NULL | Waiting lists (Phase 6) |
| `KB_SchedulePeriods` | TenantId, SchedulePeriodId, Name, StartLocalDate, EndLocalDate, Kind (Term/Season/Holiday) | Term schedules (capability `SchedulePeriods`) |

#### 4.8 as built in Phase 4 (migration `0005_Booking_Engine.sql`)

* **Built:** `KB_AppointmentStatuses` and `KB_AppointmentStatusTransitions` (seeded by
  `seed/006_AppointmentStatuses.sql`, including the `Reserved` status for holds), `KB_Appointments`,
  `KB_AppointmentServices`, `KB_AppointmentStaff`, `KB_AppointmentResources`, `KB_AppointmentAttendees`,
  `KB_AppointmentStatusHistory`, `KB_OutboxEvents`, and `KB_ServiceResources` (§4.7).
* **Changed:** `KB_ServiceRequirements` gains `OffsetMinutes` and `DurationMinutes` (ADR-041);
  `KB_StaffServices` gains `PriceOverride` (ADR-044).
* **Allocations** also store the held span (`StartUtc`, `EndUtc`) as well as the blocked span, and a
  `SequenceNo` linking them to the service on the appointment. Attendees have `Places`.
* **Deferred to Phase 6:** `PaymentState`, `RecurrenceRuleId`, `OnlineMeetingUrl` and `IsConfidential` on
  appointments, `KB_AppointmentRecurrence*`, `KB_AppointmentLinks`, `KB_AppointmentAuditHistory` (the general
  audit log is used), `KB_WaitingListEntries`, `KB_SchedulePeriods`, `CustomerPackageId` on attendees.
* **Procedures:** `KB_SP_Appointment_Create`, `_Update` (also used for moves and resizes), `_ChangeStatus`
  (also confirm, release and cancel), `_Get`, `_CheckConflicts`, `_ReleaseExpiredHolds`,
  `KB_SP_AppointmentAttendee_Add|Remove`, `KB_SP_AppointmentStatus_List`, `KB_SP_Availability_GetContext`
  (the context the spec calls `KB_SP_Appointment_GetAvailability`), `KB_SP_OutboxEvent_ListPending`,
  `KB_SP_ServiceResource_Replace`, `KB_SP_StaffService_SetPrice`. The diary list procedures come with the diary
  in Phase 5.
* **Table types:** `KB_TT_AppointmentService`, `KB_TT_Allocation`, `KB_TT_Attendee`, `KB_TT_IdAmount`.

#### 4.8 added in Phase 5 (diary)

* **No migration.** One repeatable procedure: `KB_SP_Appointment_ListForDiary` (`@TenantId`, `@FromUtc`,
  `@ToUtc`, optional `@LocationId`) returns the appointments overlapping the visible range (with the primary
  customer, first service and its colour, places taken and service count), then their staff and resource
  allocations. It seeks `IX_KB_Appointments_Tenant_Start` from 24 hours before the range (the longest allowed
  appointment) and leaves out expired holds. With a location it also lists appointments at customers' premises.
* Working hours, time off, closures and opening hours for the diary's shading come from the existing
  `KB_SP_Availability_GetContext`, so the diary needs two round trips per visible range.

#### 4.8 added in Phase 6 (migration `0006_Advanced_Booking.sql`)

* **Recurrence:** `KB_AppointmentRecurrenceRules` (Frequency Daily/Weekly/Fortnightly/Monthly, Interval,
  WeekdayMask Monday = 1 … Sunday = 64, DayOfMonth, StartLocalDate, StartLocalTime, TimeZoneId, EndLocalDate,
  OccurrenceCount, SchedulePeriodId, HorizonWeeks, MaterialisedUntilLocalDate, TemplateAppointmentId,
  ParentRecurrenceRuleId for a "this and following" split, IsActive) and `KB_AppointmentRecurrenceExceptions`
  (one row per rule and local date, Kind Skipped/Cancelled/Conflict, ReasonCode). `KB_Appointments` gains
  `RecurrenceRuleId` and `OccurrenceLocalDate`, with a unique filtered index on (TenantId, RecurrenceRuleId,
  OccurrenceLocalDate) so a date is never booked twice for a series. Planned `WeekOfMonth`, `Moved` and
  `ReplacementAppointmentId` were not needed: a moved occurrence is simply an appointment of the series on
  that date.
* **Waiting lists:** `KB_WaitingListEntries` targets either an appointment (a full session) or a service with a
  preferred window (CHECK: exactly one), with Places, Status (Waiting/Offered/Accepted/Declined/Expired/Removed),
  OfferedUtc, OfferExpiresUtc, OfferedAppointmentId, OfferedStartUtc, ResultAppointmentId, ClosedUtc.
* **Packages:** `KB_ServicePackages` (Name, ServiceId, SessionCount, PriceAmount, CurrencyCode, ValidityDays,
  IsActive) and `KB_CustomerPackages` (sessions total and used, CHECK `SessionsUsed BETWEEN 0 AND
  SessionsTotal`, PurchasedUtc, ExpiresUtc, CancelledUtc). `KB_AppointmentAttendees` gains `CustomerPackageId`.
* **Links:** `KB_AppointmentLinks` (FromAppointmentId, ToAppointmentId, LinkKind FollowUp/Collection).
* **Areas, periods, combinations:** `KB_ServiceAreas` (Name, TravelMinutes), `KB_ServiceAreaPostcodes`
  (normalised prefixes, upper case without spaces), `KB_StaffServiceAreas`; `KB_SchedulePeriods` (Kind
  Term/Season/Course); `KB_ResourceCombinations` and `KB_ResourceCombinationMembers` (two or more non-pooled
  resources of one type).
* **Table type:** `KB_TT_Text` (Value NVARCHAR(100)).
* **Procedures (151 in total):** `KB_SP_RecurrenceRule_Create|Attach|Get|SetMaterialised|End|ListDue`,
  `KB_SP_RecurrenceException_Set`; `KB_SP_WaitingList_Add|Get|ListOpen|Offer|Close|ExpireOffers`;
  `KB_SP_ServicePackage_List|Save`, `KB_SP_CustomerPackage_Sell|ListForCustomer|Redeem|Return`;
  `KB_SP_AppointmentLink_Add|List`, `KB_SP_AppointmentAttendee_SetAttendance`;
  `KB_SP_ServiceArea_List|Save|Match`; `KB_SP_SchedulePeriod_List|Save`; `KB_SP_ResourceCombination_List|Save`.
  Changed: `KB_SP_AppointmentAttendee_Remove` returns the appointment's id, start, status and row version;
  `KB_SP_Appointment_Get` and `_ListForDiary` return the series columns; `KB_SP_Appointment_Create` accepts the
  `Recurrence` source without a member (the horizon job) and audits it as `System` (ADR-053).
* **Concurrency:** `KB_SP_CustomerPackage_Redeem` reads the package with `UPDLOCK, HOLDLOCK` before checking the
  balance, so simultaneous redemptions cannot overdraw it (ADR-055); group places are still guarded by
  `KB_SP_AppointmentAttendee_Add` (Phase 4).

#### Added in Phase 8 (migration `0007_Public_Booking.sql`)

* **Schema:** `KB_ServiceRecipients.CreatedByUserId` is nullable: recipients named by a customer online have no
  creating user (ADR-064).
* **Procedures (new):** `KB_SP_Tenant_GetPublicProfileBySlug` (an active business with a template, by slug: id,
  public id, name, time zone, culture and currency only); `KB_SP_Customer_SavePublic` (find by email or add a
  customer, plus address and recipient, in one transaction, audited as `Public`; never changes an existing
  customer); `KB_SP_Appointment_ListPublicSessions` (scheduled group sessions of a service with places left,
  excluding reservations and cancelled or finished sessions).
* **Tenant isolation:** every procedure takes `@TenantId`, resolved by the server from the slug; the page only
  sees public ids.

### 4.9 Subscriptions and entitlements

See [PRICING.md](PRICING.md).

| Table | Key columns | Notes |
|---|---|---|
| `KB_SubscriptionPlans` | PlanId, Code (`Free`, `Standard`, `Professional`), SortOrder, IsPublic, IsRecommended, IsDefaultForNewTenants | Names come from translations |
| `KB_SubscriptionPlanPrices` | PlanPriceId, PlanId, CurrencyCode, BillingInterval (Month/Year), Amount, StripeProductId, StripePriceId (unique), IsActive, IsLegacy, ValidFromUtc | Legacy prices kept for existing subscribers |
| `KB_SubscriptionFeatures` | FeatureKey, ValueType (Boolean/Limit), SortOrder, IsVisibleOnPricing | |
| `KB_SubscriptionPlanFeatures` | PlanId, FeatureKey, BoolValue NULL, LimitValue NULL | `LimitValue` NULL = unlimited (fair use) |
| `KB_TenantSubscriptions` | TenantId, TenantSubscriptionId, PlanId, PlanPriceId NULL, Status (Active/Trialing/PastDue/GracePeriod/Canceled/Incomplete), StripeCustomerId, StripeSubscriptionId (unique), CurrentPeriodStartUtc, CurrentPeriodEndUtc, CancelAtPeriodEnd, GraceEndsUtc NULL, LastStripeEventCreatedUtc, RowVersion | One current row per tenant (filtered unique index) |
| `KB_TenantEntitlementOverrides` | TenantId, FeatureKey, BoolValue NULL, LimitValue NULL, Reason, ExpiresUtc NULL, CreatedByUserId | Audited exceptions |
| `KB_SubscriptionUsage` | TenantId, FeatureKey, PeriodStartLocalDate, UsedCount, RowVersion | Counter per tenant/feature/month, locked with `UPDLOCK` during consumption |
| `KB_SubscriptionEvents` | TenantId, SubscriptionEventId, EventType, FromPlanId, ToPlanId, StripeEventId NULL, CreatedUtc | History for billing pages and audits |

**As built (Phase 9):** migration `0008_Subscription_Entitlements.sql` creates these tables (the subscription
status column is `StatusCode`, with `IsCurrent` and a filtered unique index on `TenantId`); seed
`007_SubscriptionPlans.sql` loads the three plans, 24 features, plan values and GBP prices. Functions
`KB_FN_TenantCurrentPlan`, `KB_FN_TenantEntitlements`, `KB_FN_TenantLimitUsage`. Procedures
`KB_SP_Entitlement_ListForTenant`, `KB_SP_SubscriptionPlan_ListPublic`, `KB_SP_SubscriptionUsage_Consume`,
`KB_SP_SubscriptionUsage_GetSummary`, `KB_SP_SubscriptionLimit_Ensure`, `KB_SP_SubscriptionLimit_Remediate`,
`KB_SP_TenantSubscription_ChangePlan`, `KB_SP_TenantEntitlementOverride_Save`,
`KB_SP_TenantEntitlementOverride_Delete`; `KB_SP_Tenant_Create` starts every business on the default plan, and the
staff, location and resource create/update procedures call `KB_SP_SubscriptionLimit_Ensure`.

### 4.10 Payments (Stripe) — as built in Phase 10 (migration 0009)

| Table | Key columns | Notes |
|---|---|---|
| `KB_StripeCustomers` | TenantId (PK), StripeCustomerId (unique), CreatedUtc | The business as a platform customer (subscriptions now, SMS in Phase 11). An existing row wins over a second create |
| `KB_ConnectedStripeAccounts` | TenantId (PK), StripeAccountId (unique), ChargesEnabled, PayoutsEnabled, DetailsSubmitted, CardPaymentsStatus, DefaultCurrency, Country, UpdatedFromStripeUtc | One Standard account per business; `CanAcceptPayments` = charges enabled and `card_payments` active |
| `KB_StripeWebhookEvents` | StripeWebhookEventId, StripeEventId (unique), Endpoint (Platform/Connect), StripeAccountId NULL, EventType, ObjectType, ObjectId, EventCreatedUtc, ApiVersion, ProcessingStatus (Pending/Processing/Processed/Ignored/Failed/Dead), Attempts, NextAttemptUtc, LockedUntilUtc, LastError, ReceivedUtc, ProcessedUtc | Idempotent inbox. **No payload** is stored: objects are re-fetched (ADR-074) |
| `KB_PaymentCheckouts` | TenantId, PaymentCheckoutId, PublicId, AppointmentId, CustomerId, Kind (Deposit/Full), Amount, CurrencyCode, ApplicationFeeAmount, StripeAccountId, StripeCheckoutSessionId (filtered unique), StripePaymentIntentId, StatusCode (Pending/Paid/Expired/Failed/Cancelled/Refunded), ExpiresUtc, CompletedUtc | One per paid-booking attempt; replaces the planned `KB_BookingPaymentReservations` (the hold itself is the engine's) |
| `KB_AppointmentPayments` | TenantId, AppointmentPaymentId, AppointmentId, PaymentCheckoutId, Kind, Amount, RefundedAmount, CurrencyCode, StripeAccountId, StripePaymentIntentId (unique), StatusCode (Succeeded/PartiallyRefunded/Refunded), PaidUtc | Recorded once per PaymentIntent |
| `KB_PaymentRefunds` | TenantId, PaymentRefundId, AppointmentPaymentId, Amount, StripeRefundId (filtered unique), StatusCode (Pending/Succeeded/Failed/Canceled/RequiresAction), Reason, RequestedByUserId NULL, CreatedUtc, UpdatedUtc | Created before Stripe is called; RefundedAmount counts only Succeeded |
| `KB_BillingInvoices` | TenantId, StripeInvoiceId (unique), Number, StatusCode (draft/open/paid/uncollectible/void), AmountDue, AmountPaid, CurrencyCode, HostedInvoiceUrl, InvoicePdfUrl, PeriodStartUtc, PeriodEndUtc, CreatedUtc | Billing history (spec §23) |

`KB_PaymentSettings` was not needed: the deposit policy is the template's `Deposits` capability with the business's
overrides (ADR-077), and the platform fee is installation configuration (`Stripe:ApplicationFeeBasisPoints`).

### 4.11 SMS and notifications

See [SMS.md](SMS.md) for semantics. The wallet, ledger, packages, prices, purchases and reservations were built in
Phase 11 (migration `0010_Sms_Credit_Wallet.sql`, seed `008_SmsCreditPackages.sql`); messages, notifications,
alerts and automatic top-up in Phase 12 (migration `0011_Sms_Notifications.sql`, seed `009_NotificationTemplates.sql`).

| Table | Key columns | Notes |
|---|---|---|
| `KB_SmsWallets` | TenantId (PK), AvailableCredits, ReservedCredits, LifetimePurchased, LifetimeConsumed, RowVersion | `CHECK (AvailableCredits >= 0 AND ReservedCredits >= 0)` |
| `KB_SmsCreditTransactions` | TenantId, SmsCreditTransactionId, Kind (Purchase/Reserve/Consume/Release/UsageCorrection/RefundAdjustment/AdminAdjustment/AutoTopUp/ProviderVarianceAbsorbed), AvailableDelta, ReservedDelta, AvailableAfter, ReservedAfter, IdempotencyKey, Reference (purchase id/reservation id/message id), ActorUserId, Note, CreatedUtc | **Append-only ledger**, `UNIQUE (TenantId, IdempotencyKey)`, guard trigger rejects UPDATE/DELETE |
| `KB_SmsCreditPackages` | SmsCreditPackageId, Code, Credits, IsVisible, IsRecommended, IsAvailable, SortOrder | Platform configuration |
| `KB_SmsCreditPackagePrices` | SmsCreditPackagePriceId, SmsCreditPackageId, CurrencyCode, Amount, StripePriceId (unique), IsActive | Per currency |
| `KB_SmsCreditPurchases` | TenantId, SmsCreditPurchaseId, SmsCreditPackageId, SmsCreditPackagePriceId, Credits, Amount, CurrencyCode, StripePriceId, StripeCheckoutSessionId / StripePaymentIntentId (unique), StatusCode (Pending/Paid/Expired/PartiallyRefunded/Refunded), IsAutomatic, RequestedByUserId, RefundedAmount, CreditsRemoved, RefundShortfall, CreditedUtc | Credited only after verified payment |
| `KB_SmsCreditReservations` | TenantId, SmsCreditReservationId, Reference (unique per tenant; the message), CreditsReserved, CreditsConsumed, BilledCredits, StatusCode (Active/Consumed/Released), ExpiresUtc, SettledUtc | Expired holds are released by the worker |
| `KB_SmsSettings` | TenantId (PK), RemindersEnabled, ConfirmationsEnabled, CancellationsEnabled, ReschedulesEnabled (all default 0), SenderId VARCHAR(11), AutoTopUpEnabled, AutoTopUpThreshold, AutoTopUpPackageCode, AutoTopUpMonthlyLimit, AutoTopUpMaxPerMonth, AutoTopUpNotify, StripePaymentMethodId, AutoTopUpConsentUtc/ByUserId/Version, AutoTopUpPausedReason, RowVersion | A check requires every auto top-up field when it is on. Created by `KB_SP_Tenant_Create`, backfilled by 0011 |
| `KB_SmsReminderRules` | TenantId, SmsReminderRuleId, LeadMinutes (30–10080, unique per tenant), IsActive | Defaults 1440 and 120 |
| `KB_SmsBalanceNotifications` | TenantId + Threshold (PK), IsArmed, LastNotifiedUtc | Defaults 50, 20, 0 |
| `KB_NotificationTemplates` | NotificationTemplateId, TenantId NULL, Kind (Confirmation/Reminder/Cancellation/Reschedule/LowBalance/SmsNotSent/AutoTopUpSucceeded/AutoTopUpFailed), Channel (Sms/Email), Culture (en-GB/fr-FR), Subject, Body NVARCHAR(1000) | NULL tenant = platform default (seed 009); a tenant row overrides it; filtered unique indexes |
| `KB_NotificationQueue` | NotificationQueueId, TenantId, Kind, Channel, AppointmentId, CustomerId, SmsReminderRuleId, AppointmentStartUtc, ScheduledForUtc, StaleAfterUtc, IdempotencyKey (unique), DataJson, StatusCode (Pending/Processing/Sent/Skipped/Cancelled/Failed/FailedInsufficientCredits), Reason, Attempts, NextAttemptUtc, LeaseUntilUtc, LastError, CompletedUtc | The generic email and SMS queue (spec §30); also the notification history |
| `KB_SmsMessages` | TenantId, SmsMessageId, NotificationQueueId (unique), CustomerId, ToNumber, Body, Encoding, SegmentsEstimated, SegmentsBilled, CreditReference, ProviderCode, ProviderMessageId (unique per provider), StatusCode (Pending/Submitting/Submitted/Sent/Delivered/Failed/Undelivered), ErrorCode, CreditsSettled, SubmittedUtc, FinalUtc | One per queue item |
| `KB_SmsDeliveryEvents` | TenantId, SmsDeliveryEventId, SmsMessageId, StatusCode, ProviderStatus, ErrorCode, ReceivedUtc | Every provider status received |

`KB_SmsCreditPurchases` gains the filtered unique index `UX_KB_SmsCreditPurchases_OneAutoPending` (one automatic
purchase in flight per business).

### 4.12 Infrastructure tables

| Table | Notes |
|---|---|
| `KB_OutboxEvents` | Transactional outbox written by booking and billing procedures (`EventType`, `TenantId`, `AggregateId`, `PayloadJson`, `CreatedUtc`, `ProcessedUtc`). Consumed by workers that schedule notifications |
| `KB_JobQueue` | Generic durable jobs (webhook processing, recurrence horizon extension, hold cleanup, auto top-up checks) with lease-based dequeue |
| `KB_SchemaVersions` | Journal of executed migration and seed scripts |

Phase 13 (migration `0012_Administration.sql`) adds no tables: `CK_KB_AuditLogs_ActorKind` also allows
`PlatformAdmin`, and four indexes serve the platform audit view (`IX_KB_AuditLogs_CreatedUtc`), the dashboard's
recent activity (`IX_KB_AppointmentStatusHistory_Recent`) and the failure lists (`IX_KB_NotificationQueue_Failures`,
`IX_KB_StripeWebhookEvents_Failures`). See [ADMINISTRATION.md](ADMINISTRATION.md).

### 4.13 Refinements against spec §31

| Spec name | Decision |
|---|---|
| `KB_ServiceStaff` and `KB_StaffServices` | Merged into `KB_StaffServices` (same relationship) |
| `KB_ServiceResources` | Kept for specific resource eligibility and per-resource pricing. Generic requirements moved to `KB_ServiceRequirements` |
| `KB_DiaryTemplateFeatures` | Kept; links template versions to capabilities with parameters |
| `KB_Roles` | Kept for tenant roles. Platform roles split into `KB_PlatformRoles` for Identity |
| `KB_CustomerContacts` | Kept for extra contacts; primary email/phone on `KB_Customers` for fast search |
| Added | `KB_Industries`, `KB_Capabilities`, `KB_CapabilityFeatureRequirements`, `KB_TemplateDefault*`, `KB_TemplateStatuses`, `KB_Translations`, `KB_SettingDefinitions`, `KB_Addresses`, `KB_ServiceAreas`, `KB_ServiceRequirements`, `KB_CustomerPackages`, `KB_AppointmentStatuses`, `KB_AppointmentStatusTransitions`, `KB_AppointmentLinks`, `KB_WaitingListEntries`, `KB_SchedulePeriods`, `KB_TenantEntitlementOverrides`, `KB_PaymentSettings`, `KB_StripeCustomers`, `KB_SmsCreditPackagePrices`, `KB_SmsReminderRules`, `KB_OutboxEvents`, `KB_JobQueue`, `KB_SchemaVersions`, `KB_DataProtectionKeys`, `KB_UserClaims`, `KB_UserLogins`, `KB_UserTokens`, `KB_TenantInvitations` |

Each added table supports a specification requirement; none exists only to mirror a name.

---

## 5. Key indexes

| Index | Purpose |
|---|---|
| `IX_KB_Appointments_Tenant_Start` on `(TenantId, StartUtc) INCLUDE (EndUtc, StatusCode, LocationId)` | Diary range queries |
| `IX_KB_AppointmentStaff_Tenant_Staff_Block` on `(TenantId, StaffId, BlockStartUtc) INCLUDE (BlockEndUtc, IsActive, HoldExpiresUtc)` | Conflict checks and staff diary columns |
| `IX_KB_AppointmentResources_Tenant_Resource_Block` on `(TenantId, ResourceId, BlockStartUtc) INCLUDE (BlockEndUtc, Quantity, IsActive, HoldExpiresUtc)` | Same for resources |
| `IX_KB_AppointmentAttendees_Tenant_Customer` on `(TenantId, CustomerId, AppointmentId)` | Customer history |
| `IX_KB_Customers_Tenant_NormalizedSearch` on `(TenantId, DisplayName)` plus email/phone indexes | Search |
| `UQ_KB_Tenants_Slug` | Public booking |
| `IX_KB_NotificationQueue_Due` on `(Status, ScheduledForUtc) INCLUDE (LeaseUntilUtc)` | Dispatch |
| `UQ_KB_SmsCreditTransactions_Tenant_Idempotency` | Ledger idempotency |
| `UQ_KB_StripeWebhookEvents_EventId` | Webhook idempotency |

Overlap queries bound the scan with a maximum block length: `BlockStartUtc >= @Start - @MaxBlock`
`AND BlockStartUtc < @End AND BlockEndUtc > @Start`, where `@MaxBlock` is a platform constant
(for example 24 hours, the longest allowed single allocation). This keeps conflict checks as
short index seeks.

---

## 6. Error number catalogue

Procedures raise these with `THROW`. `SqlErrorTranslator` maps them to typed exceptions and
localised messages.

| Number | Meaning | C# exception |
|---|---|---|
| 50400 | Validation failed (message contains a stable reason code) | `DomainValidationException` |
| 50403 | Cross-tenant or unauthorised access | `TenantAccessDeniedException` |
| 50404 | Not found within tenant | `NotFoundException` |
| 50409 | Optimistic concurrency conflict | `ConcurrencyConflictException` |
| 50410 | Immutable record (e.g. published template) | `ImmutableRecordException` |
| 51001 | Booking conflict (staff/resource unavailable) | `BookingConflictException` |
| 51002 | Capacity exceeded (group or pooled resource) | `CapacityExceededException` |
| 51003 | Invalid status transition | `InvalidStatusTransitionException` |
| 51004 | Reservation expired | `ReservationExpiredException` |
| 52001 | Usage limit exceeded (message is the feature key) | `DomainValidationException("Subscription.LimitReached.<FeatureKey>")` (ADR-067) |
| 53001 | Insufficient SMS credits | `InsufficientSmsCreditException` |
| 53002 | Duplicate idempotency key with different payload | `IdempotencyConflictException` |
| 54001 | Payment state conflict | `PaymentStateException` |

Duplicate idempotency keys with the **same** payload return the original result rather than an
error.

---

## 7. Stored procedure catalogue (initial)

Procedures are added phase by phase. This list fixes the naming and responsibilities.
`(T)` = tenant-scoped (`@TenantId` first).

**Tenancy and identity (Phase 1)**
`KB_SP_Tenant_Create`, `KB_SP_Tenant_Get` (T), `KB_SP_Tenant_GetPublicProfileBySlug`,
`KB_SP_Tenant_Update` (T), `KB_SP_Tenant_IsSlugAvailable`, `KB_SP_TenantUser_ListForUser`,
`KB_SP_TenantUser_GetMembership`, `KB_SP_TenantUser_List` (T), `KB_SP_TenantUser_UpdateRole` (T),
`KB_SP_TenantInvitation_Create` (T), `KB_SP_TenantInvitation_Accept`,
`KB_SP_User_Create`, `KB_SP_User_Update`, `KB_SP_User_Delete`, `KB_SP_User_GetById`,
`KB_SP_User_GetByNormalizedUserName`, `KB_SP_User_GetByNormalizedEmail`,
`KB_SP_UserClaim_List`, `KB_SP_UserClaim_Add`, `KB_SP_UserClaim_Replace`, `KB_SP_UserClaim_Remove`,
`KB_SP_UserClaim_ListUsersForClaim`, `KB_SP_UserLogin_Add`, `KB_SP_UserLogin_Remove`,
`KB_SP_UserLogin_List`, `KB_SP_UserLogin_Find`, `KB_SP_UserToken_Get`, `KB_SP_UserToken_Set`,
`KB_SP_UserToken_Remove`, `KB_SP_Role_Create`, `KB_SP_Role_Update`, `KB_SP_Role_Delete`,
`KB_SP_Role_GetById`, `KB_SP_Role_GetByNormalizedName`, `KB_SP_UserRole_Add`,
`KB_SP_UserRole_Remove`, `KB_SP_UserRole_List`, `KB_SP_UserRole_ListUsersInRole`,
`KB_SP_RoleClaim_List`, `KB_SP_RoleClaim_Add`, `KB_SP_RoleClaim_Remove`,
`KB_SP_UserPreference_Get`, `KB_SP_UserPreference_Set`, `KB_SP_DataProtectionKey_List`,
`KB_SP_DataProtectionKey_Store`, `KB_SP_AuditLog_Write`.

**Configuration (Phase 2)**
`KB_SP_BusinessCategory_List`, `KB_SP_Industry_List`, `KB_SP_Capability_List`,
`KB_SP_Capability_Upsert` (deployment seed), `KB_SP_TemplateVersion_Import`,
`KB_SP_TemplateVersion_Validate`, `KB_SP_TemplateVersion_Publish`, `KB_SP_TemplateVersion_Retire`,
`KB_SP_TemplateVersion_Get`, `KB_SP_TemplateVersion_Export`, `KB_SP_Terminology_GetForTenant` (T),
`KB_SP_Terminology_SetTenantOverride` (T), `KB_SP_BusinessFeatureOverride_Set` (T),
`KB_SP_TenantConfiguration_Get` (T), `KB_SP_Tenant_ApplyTemplate` (T),
`KB_SP_CustomFieldDefinition_*` (T), `KB_SP_CustomFieldValue_Set` (T).

**Business management (Phase 3)**
`KB_SP_Customer_Get|List|Search|Create|Update|Archive|Export|Anonymise` (T),
`KB_SP_Staff_*`, `KB_SP_StaffAvailability_*`, `KB_SP_StaffTimeOff_*`, `KB_SP_Service_*`,
`KB_SP_ServiceRequirement_*`, `KB_SP_Resource_*`, `KB_SP_ResourceType_*`, `KB_SP_Location_*`,
`KB_SP_LocationWorkingHours_*`, `KB_SP_LocationClosure_*`, `KB_SP_ServiceRecipient_*` (all T).

**Booking engine (Phase 4)**
`KB_SP_Appointment_Get`, `KB_SP_Appointment_ListForDiary`, `KB_SP_Appointment_List`,
`KB_SP_Appointment_Create`, `KB_SP_Appointment_Update`, `KB_SP_Appointment_Reschedule`,
`KB_SP_Appointment_Cancel`, `KB_SP_Appointment_ChangeStatus`, `KB_SP_Appointment_CheckConflicts`,
`KB_SP_Appointment_GetAvailability` (alias name required by spec; returns the availability
context, see ARCHITECTURE §7.7), `KB_SP_Appointment_ConfirmReservation`,
`KB_SP_Appointment_ReleaseReservation`, `KB_SP_Appointment_ReleaseExpiredHolds`,
`KB_SP_AppointmentAttendee_Add|Remove` (all T).

**Entitlements (Phase 9)**
`KB_SP_Entitlement_GetForTenant` (T), `KB_SP_SubscriptionUsage_Consume` (T),
`KB_SP_SubscriptionUsage_Get` (T), `KB_SP_SubscriptionPlan_ListPublic`,
`KB_SP_Admin_SubscriptionPlanFeature_Set`.

**Stripe (Phase 10, as built)**
Inbox: `KB_SP_StripeWebhookEvent_Receive`, `_Claim` (leased, `UPDLOCK, READPAST`), `_Complete`, `_Fail` (backoff, Dead after 8).
Billing: `KB_SP_StripeCustomer_Get` (T), `KB_SP_StripeCustomer_Save` (T), `KB_SP_TenantSubscription_ApplyStripe` (tenant from
the customer), `KB_SP_BillingInvoice_Save`, `KB_SP_BillingInvoice_ListForTenant` (T), `KB_SP_SubscriptionPlanPrice_SetStripeIds`,
`KB_SP_SubscriptionPlanPrice_GetForCheckout`.
Connect: `KB_SP_ConnectedAccount_Get` (T), `KB_SP_ConnectedAccount_Save` (T), `KB_SP_ConnectedAccount_UpdateStatus` (by account).
Customer payments: `KB_SP_PaymentCheckout_Create` (T), `_SetSession` (T), `_Get` (T), `_GetBySession`, `_RecordPayment` (T),
`_SetStatus` (T, conditional), `_ListStale`; `KB_SP_AppointmentPayment_ListForTenant` (T), `KB_SP_AppointmentPayment_Get` (T);
`KB_SP_PaymentRefund_Create` (T, locked over-refund guard), `_SetStripe` (T), `_ApplyStripe` (tenant from intent and account),
`_ListForPayment` (T).

**SMS (Phases 11–12)**
As built in Phase 11: `KB_SP_SmsWallet_Get`, `_Reserve`, `_Consume`, `_Release`, `_SettleUsage`, `_Adjust`,
`_ListTransactions`, `_Reconcile`, `_ReleaseExpired`; `KB_SP_SmsCreditPackage_ListAvailable`,
`KB_SP_SmsCreditPackagePrice_SetStripeIds`; `KB_SP_SmsCreditPurchase_Create`, `_SetSession`, `_Get`,
`_ListForTenant`, `_Complete`, `_Expire`, `_ApplyRefund`. Phase 12: `KB_SP_SmsMessage_*`,
`KB_SP_SmsBalanceNotification_Evaluate`.

As built in Phase 12: `KB_SP_SmsSettings_Get`, `_Save`; `KB_SP_SmsReminderRule_Add`, `_Remove`;
`KB_SP_SmsBalanceNotification_SetThresholds`, `_EvaluateAll`; `KB_SP_NotificationTemplate_ListForTenant`, `_Save`;
`KB_SP_Notification_ScheduleFromOutbox`, `_PlanReminders`; `KB_SP_NotificationQueue_Claim`, `_GetSmsContext`,
`_GetEmailContext`, `_Complete`, `_Retry`, `_ListForTenant`; `KB_SP_SmsMessage_Create`, `_SetStatus`,
`_ApplyProviderStatus`, `_MarkSettled`, `_ListUnsettled`; `KB_SP_Customer_SetSmsOptOut`;
`KB_SP_SmsAutoTopUp_Configure`, `_SetPaymentMethod`, `_Begin`; `KB_SP_SmsCreditPurchase_SetPaymentIntent`,
`_CompletePaymentIntent`, `_FailPaymentIntent`, `_Abandon` (29). Platform jobs take an optional `@OnlyTenantId`.

As built in Phase 13: `KB_SP_Dashboard_GetSummary`; `KB_SP_PlatformAdministrator_Grant`; `KB_SP_PlatformStatistics_Get`;
`KB_SP_Tenant_ListForAdmin`, `_GetForAdmin`; `KB_SP_SubscriptionPlan_ListForAdmin`, `_Update`;
`KB_SP_SubscriptionPlanFeature_Save`; `KB_SP_SubscriptionPlanPrice_Add`; `KB_SP_SmsCreditPackage_ListForAdmin`,
`_Save`; `KB_SP_SmsCreditPackagePrice_Add`; `KB_SP_TemplateCatalog_ListForAdmin`; `KB_SP_Industry_SetActive`;
`KB_SP_BusinessCategory_SetActive`; `KB_SP_StripeWebhookEvent_ListForAdmin`, `_Requeue`;
`KB_SP_NotificationQueue_ListFailures`; `KB_SP_SmsWallet_ListForAdmin`; `KB_SP_PlatformTransaction_List`;
`KB_SP_AuditLog_List` (22). Both `SetStripeIds` procedures now only fill a missing Stripe price id (ADR-095).

As built in Phase 15 (no migration): `KB_SP_Health_Check` (database time and latest migration, for the readiness
probe); `KB_SP_PaymentReconciliation_Check` (read-only reconciliation of Stripe payments, SMS purchases, the wallet
ledger, invoices and webhooks, ADR-102) (2). Permissions reviewed: `kb_app_executor` holds only EXECUTE on `KB_SP_`
procedures and `KB_TT_` types (SECURITY_REVIEW).

**Infrastructure**
`KB_SP_OutboxEvent_Dequeue`, `KB_SP_OutboxEvent_MarkProcessed`, `KB_SP_Job_Enqueue`,
`KB_SP_Job_Dequeue`, `KB_SP_Job_Complete`, `KB_SP_Job_Fail`, `KB_SP_NotificationQueue_*`.

**Functions**
`KB_FN_IntervalsOverlap(@aStart, @aEnd, @bStart, @bEnd)`,
`KB_FN_CalculateAppointmentDuration(@Duration, @Prep, @Cleanup, @Travel)`,
`KB_FN_GetWorkingMinutes` and `KB_FN_IsWorkingDay` (inline table-valued, operating on
pre-resolved local-day rows; time-zone conversion stays in C#, ARCHITECTURE §7.8).

---

## 8. Security model

```sql
-- /database/security
CREATE ROLE kb_app_executor;      -- application runtime
CREATE ROLE kb_app_reporting;     -- optional read-only reporting procedures (future)
```

* The application login maps to a user that is a member of `kb_app_executor` only. It has no
  `SELECT/INSERT/UPDATE/DELETE` on any table and is not `db_owner`.
* `security/Grants.sql` runs on every update and grants EXECUTE on every `KB_SP_` procedure and
  every `KB_TT_` table type to `kb_app_executor`. An architecture test checks that the procedure
  files and the `KbProcedures` catalogue in C# match.
* Ownership chaining (all objects owned by `dbo`) allows procedures to access tables.
* The deployment login (`db_owner` or `db_ddladmin` + grant rights) is used only by the migration runner.
* Integration tests run as a login with the same `kb_app_executor` membership, so a missing
  grant fails a test instead of production.

---

## 9. Deployment and change control

Every change is a SQL file in `/database`, applied by `tools/Booker.DbMigrate` (ADR-005):

```
dotnet run --project tools/Booker.DbMigrate -- --connection "<deployment connection string>" [--create] [--dry-run]
```

The connection string can come from `BOOKER_DB_CONNECTION` instead. The runner applies, in order:

| Folder | Kind | Rule |
|---|---|---|
| `migrations/NNNN_Description.sql` | Migration | Runs once, in number order, in a transaction (unless the file contains `-- kb:no-transaction`). Journalled with a SHA-256 checksum. |
| `functions/`, `stored-procedures/`, `seed/` | Repeatable | `CREATE OR ALTER` / `MERGE`. Re-run when the file's checksum changes. |
| `security/Grants.sql` | Always | Runs on every update. |
| `seed/templates/*.json` | Template | Validated and published through the application (`TemplateImporter`); an unchanged published version is skipped. |

Seed data after Phase 7: 12 business categories with names and descriptions (`003`), 64 industries with
English and French names (`005`, ids category × 100 + n) and 12 platform templates, one per category (ADR-058).

* `KB_SchemaVersions` (created by `runner/journal-ensure.sql`) records each script, its kind, checksum,
  first and last applied time and who applied it.
* The update stops, with the file name and line, when: an applied migration has been edited or deleted;
  a new migration is numbered below an applied one; two migrations share a number; a script fails (that
  script's transaction is rolled back and it is not journalled); or a published template file has changed.
* `--dry-run` lists what would run and changes nothing. `--create` creates the database (UTF-8 collation)
  if it is missing. `--skip-templates` applies the scripts only.
* Writing a migration: new number, `KB_` names, no procedures or functions (an architecture test checks
  this), and a recovery note in the header comment. Never edit a migration that has run anywhere.
* **Recovery**: take a backup (or point-in-time restore point) before every Production update. Roll back a
  destructive change by restoring; roll back a procedure-only change by deploying the previous files.
* Local development: SQL Server Developer edition or the `mcr.microsoft.com/mssql/server` container.
  The integration tests build every test database with the same runner.
