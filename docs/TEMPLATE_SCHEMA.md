# Booker Industry Template Schema

| | |
|---|---|
| Document status | Phase 0 deliverable, awaiting review |
| Schema version | `1.0` |
| Related | [ARCHITECTURE.md](ARCHITECTURE.md) §7–8, [DATABASE.md](DATABASE.md) §4.2 |

Templates turn the generic booking engine into an industry-specific product **without code**.
This document defines the concepts, the JSON format used to import and export templates, the
validation and compatibility rules, how tenants override settings, and worked examples
including the critical new-industry acceptance test.

---

## 1. Concepts

| Concept | What it is | Who changes it |
|---|---|---|
| **Capability** | A generic, code-implemented engine feature with a versioned parameter schema (e.g. `GroupSessions { maxCapacity }`) | Developers, under core change control (spec §42) |
| **Business category** | One of the 12 groupings (e.g. Salon & Treatment) | Platform admin (data) |
| **Industry** | A specific business type within a category (e.g. Barbers), pointing at a default template, optionally with terminology overrides | Platform admin (data) |
| **Diary template** | A stable identifier (`code`) with versions | Platform admin (data) |
| **Template version** | An immutable, published snapshot: diary layout, enabled capabilities and parameters, terminology, fields, default services, resource types, statuses, booking rules, public booking steps, display and colours | Platform admin; immutable once published |
| **Tenant overrides** | Per-business changes to settings the template marks overridable | Business owner/manager |
| **Resolved configuration** | Template version + industry overrides + tenant overrides, filtered by entitlements. The only thing the booking engine sees | Computed |

```
Capability catalogue (code)  ──►  Template version (data, immutable)
                                        │
                           Industry overrides (data)
                                        │
                           Tenant overrides (data, where overridable)
                                        │
                           Entitlement filter (subscription features)
                                        ▼
                        ResolvedBookingConfiguration  ──►  Generic booking engine
                        ResolvedPresentationConfig    ──►  Generic diary, forms, public booking
```

The engine and diary never branch on category, industry or template codes. Architecture tests
scan booking and diary code for every known industry and category code and fail if any appears.

---

## 2. Capability catalogue (schema 1.0)

Each capability has a `code`, a parameter schema version, parameters with defaults, and an
optional entitlement requirement (`KB_CapabilityFeatureRequirements`). Parameters not listed are
rejected.

| Capability | Parameters (defaults) | Engine effect | Entitlement |
|---|---|---|---|
| `StaffAllocation` | `mode`: `Required` \| `Optional` \| `None` (`Required`); `allowAnyStaff` (`true`); `maxStaffPerBooking` (1) | Adds Staff requirements; "any qualified" selection. Optional: staff are held when free and the booking goes ahead without them when nobody is free, unless staff were named | – |
| `ResourceAllocation` | `mode`: `Required` \| `Optional` (`Required`); `resourceTypeKeys` []; `allowAnyResource` (`true`); `allowCombinations` (`false`): book two or more spaces of one type together when no single one fits (ADR-056) | Adds Resource requirements from services | `ResourceScheduling` (see PRICING Q2) |
| `GroupSessions` | `defaultCapacity` (10); `maxCapacity` (100); `allowCustomerToBookMultiplePlaces` (`false`) | Capacity > 1 and attendee booking into existing sessions | `GroupBookings` |
| `AttendanceTracking` | `statuses` [`Attended`,`Absent`,`Late`] | Per-attendee attendance on group sessions | – |
| `WaitingList` | `autoOffer` (`true`); `offerExpiryMinutes` (120) | Waiting list entries and offers on cancellations | `WaitingLists` |
| `MultipleServices` | `maxServicesPerBooking` (3); `sequential` (`true`) | Multiple `KB_AppointmentServices` | – |
| `Buffers` | `preparationMinutes` (0); `cleanupMinutes` (0); `showInDiary` (`true`) | Extends blocked intervals | – |
| `TravelBuffer` | `defaultMinutes` (30); `source`: `Fixed` \| `PerServiceArea` | Adds travel to blocked interval before/after on-site bookings | – |
| `CustomerPremises` | `addressRequired` (`true`) | Appointment holds an address instead of a business location | – |
| `ServiceAreas` | `matchBy`: `PostalCodePrefix` | Restricts staff to areas | – |
| `VariableDuration` | `minMinutes`; `maxMinutes`; `stepMinutes`; `customerSelectable` (`true`) | Duration chosen per booking within bounds | – |
| `TimeBasedPricing` | `unitMinutes` (60); `roundUp` (`true`) | Price = rate × duration; rate may come from the resource or staff | – |
| `Deposits` | `defaultMode`: `None` \| `Fixed` \| `Percent` \| `Full`; `defaultValue` | Payment requirement on public bookings | `StripeCustomerPayments` + `Deposits` |
| `Recurrence` | `allowedFrequencies` [`Weekly`]; `maxOccurrences` (52); `horizonWeeks` (12) | Recurrence rules and materialisation | `RecurringAppointments` |
| `SessionPackages` | `allowPackageRedemptionOnline` (`true`) | Packages redeemed per attendee | `SessionPackages` |
| `ServiceRecipients` | `recipientTypeKey` (e.g. `Pet`, `Vehicle`, `Property`, `Student`); `required` (`false`); `fieldSetKey` | Attendee may reference a recipient with custom fields | – |
| `ConfidentialDetails` | `visibleToPermissions` [`Appointments.ViewConfidential`]; `hideServiceNameInNotifications` (`true`) | Masks notes and service names for others and in SMS/email | – |
| `OnlineMeetings` | `linkRequired` (`false`) | Meeting URL field on appointments; location optional | – |
| `LinkedAppointments` | `kinds` [`FollowUp`]; `defaultFollowUpDays` (null) | Linked appointment creation (follow-up, collection) | – |
| `JobStages` | none (stages declared in `statuses`) | Sub-statuses shown in diary and editor | – |
| `SchedulePeriods` | `kinds` [`Term`] | Term schedules constrain recurrence and availability | – |
| `CustomerHistory` | always on | Customer history panel | – |

Adding a new capability is a **core engine change** (spec §42): it needs an ADR, generic tests,
and retesting of every template. Using existing capabilities in new combinations is not.

---

## 3. Template JSON format

Templates are authored as JSON, validated against
`/database/seed/templates/schema/template.schema.json` (JSON Schema 2020-12) in C#
(`TemplateValidator`), then imported by `KB_SP_TemplateVersion_Import`, which shreds the
document into the relational tables in [DATABASE.md](DATABASE.md) §4.2. The original JSON is
kept in `SourceJson` with a SHA-256 `SourceHash` for export and audit only; runtime reads use
the relational tables.

### 3.1 Top-level structure

```jsonc
{
  "$schema": "https://www.keybooker.com/schemas/template/1.0/template.schema.json",
  "schemaVersion": "1.0",                    // format version (this document)
  "template": {
    "code": "studio.music-rehearsal",        // stable id, lowercase dotted, never reused
    "version": 1,                            // integer, increments per published version
    "category": "StudioCreative",            // KB_BusinessCategories.Code
    "industries": ["MusicRehearsalRooms"]    // KB_Industries.Code using this as default
  },
  "diary": { ... },                          // §3.2
  "capabilities": { ... },                   // §3.3
  "bookingRules": { ... },                   // §3.4
  "resourceTypes": [ ... ],                  // §3.5
  "defaultServices": [ ... ],                // §3.6
  "fields": [ ... ],                         // §3.7
  "statuses": [ ... ],                       // §3.8
  "publicBooking": { ... },                  // §3.9
  "display": { ... },                        // §3.10
  "terminology": { ... },                    // §3.11
  "translations": { ... },                   // §3.12
  "overridable": [ ... ]                     // §5
}
```

### 3.2 `diary`

| Property | Type | Rules |
|---|---|---|
| `defaultView` | `Day` \| `Week` \| `Month` \| `Agenda` | Must be allowed by entitlements at runtime; falls back to `Day` |
| `columnType` | `Staff` \| `Resource` \| `Location` \| `None` | `Staff` requires `StaffAllocation` ≠ `None`; `Resource` requires `ResourceAllocation` |
| `defaultDurationMinutes` | int 5–1440 | Multiple of `slotIntervalMinutes` |
| `slotIntervalMinutes` | 5, 10, 15, 20, 30, 60 | |
| `dayStartLocal`, `dayEndLocal` | `HH:mm` | Visible range default; working hours still apply |
| `mobileDefaultView` | `Agenda` \| `Day` | |

### 3.3 `capabilities`

An object keyed by capability code. Each entry is `{ "enabled": bool, ...parameters }`.
Unlisted capabilities are disabled. Parameters are validated against the capability's
parameter schema.

### 3.4 `bookingRules`

| Property | Default | Meaning |
|---|---|---|
| `minNoticeMinutes` | 60 | Earliest bookable time from now (public bookings) |
| `maxAdvanceDays` | 90 | Furthest bookable date |
| `cancellationNoticeMinutes` | 1440 | Customer self-cancellation cut-off |
| `defaultInitialStatus` | `Confirmed` | `Pending` requires manual confirmation |
| `publicInitialStatus` | `Confirmed` | |
| `allowDoubleBookingByStaff` | `false` | Staff users may override conflicts with permission `Appointments.Overbook` (still recorded) |

### 3.5 `resourceTypes`

`[{ "key": "RehearsalRoom", "pooled": false, "defaultCapacity": 5 }]`. Keys are referenced by
services and terminology (`Term.ResourceType.RehearsalRoom`).

### 3.6 `defaultServices`

```json
{ "key": "RoomHire", "durationMinutes": 120, "pricingMode": "PerHour",
  "price": null, "preparationMinutes": 0, "cleanupMinutes": 15, "capacity": 1,
  "requirements": [ { "kind": "Resource", "resourceTypeKey": "RehearsalRoom", "quantity": 1 } ] }
```

Prices are optional because currencies differ per tenant; onboarding asks for prices in the
tenant's currency. Names and descriptions come from `translations`.

### 3.7 `fields`

```json
{ "key": "BandName", "entity": "Appointment", "type": "Text", "required": false,
  "maxLength": 100, "showInDiary": true, "showInPublicBooking": true, "sortOrder": 10 }
```

`entity`: `Customer` | `Appointment` | `ServiceRecipient` | `Resource` | `Staff`.
`type`: `Text` | `MultilineText` | `Number` | `Date` | `Boolean` | `Choice` (with `options`).
A `Number` field on `Appointment` may set `countsAsAttendees: true` (at most one per template);
the engine then requires its value to be within the capacity of the allocated resource or the
service capacity.
Field keys are unique per entity within a template.

### 3.8 `statuses`

Sub-statuses only (base statuses are platform-defined):
`{ "code": "AwaitingParts", "baseStatus": "InProgress", "colourKey": "amber" }`.

### 3.9 `publicBooking`

`steps`: ordered subset of the step catalogue
`Service`, `Class`, `Resource`, `Staff`, `Duration`, `Date`, `DateTime`, `Participants`,
`Recipient`, `Details`, `Review`, `Payment`. Rules: `Details` and `Review` are mandatory;
`Payment` is appended automatically when the tenant requires payment; `Class` requires
`GroupSessions`; `Resource` requires `ResourceAllocation`; `Duration` requires
`VariableDuration`.

### 3.10 `display`

`appointmentLabel` (ordered list of tokens: `customer`, `service`, `resource`, `staff`,
`field:BandName`), `tooltipFields`, `colourBy` (`Service` | `Staff` | `Resource` | `Status`),
`palette` (map of service/status keys to palette colour keys, see ARCHITECTURE §13). No raw hex
colours are accepted.

### 3.11 `terminology`

Keyed by culture, then term key. Every template must provide all required keys for every
supported culture.

```json
"terminology": {
  "en-GB": { "Term.Appointment": ["Session", "Sessions"], "Term.Customer": ["Musician", "Musicians"] },
  "fr-FR": { "Term.Appointment": ["Séance", "Séances"], "Term.Customer": ["Musicien", "Musiciens"] }
}
```

Required keys: `Term.Appointment`, `Term.Customer`, `Term.Staff`, `Term.Service`,
`Term.Resource` (if `ResourceAllocation`), `Term.Location`, `Term.Recipient` (if
`ServiceRecipients`), `Term.Session` (if `GroupSessions`), `Term.ResourceType.<key>` for each
resource type. Optional: any `Term.Status.<code>` and `Term.Field.<key>`.

### 3.12 `translations`

Culture-keyed names and descriptions for the template, industries, default services, fields,
choice options and sub-statuses:
`"en-GB": { "Service.RoomHire.Name": "Room hire", "Field.BandName.Label": "Band name" }`.

---

## 4. Validation rules

`TemplateValidator` (C#, unit-tested) runs before import; `KB_SP_TemplateVersion_Import`
repeats the structural checks that protect integrity.

1. JSON Schema validation (types, required properties, enums, no unknown properties).
2. `code` matches `^[a-z0-9]+(\.[a-z0-9-]+)+$`; `version` is greater than any existing
   version of the template.
3. Every capability code exists in `KB_Capabilities` and its parameters validate against that
   capability's parameter schema.
4. Cross-rules: diary `columnType` vs capabilities; public steps vs capabilities;
   `defaultDurationMinutes` within `VariableDuration` bounds when enabled; buffers non-negative;
   recurrence frequencies valid.
5. Every referenced key (resource type, service, field, status) is declared.
6. Terminology and translations complete for **every supported culture** (en-GB and fr-FR now;
   adding a culture makes incomplete templates fail validation, which is intended).
7. Colour values are palette keys only.
8. No duplicate keys; lengths within column limits.

Validation results are returned as structured, localisable errors (path + code), which the
future Template Designer can show next to each field.

---

## 5. Overrides

* `overridable` lists the JSON paths businesses may change, for example
  `["capabilities.Buffers.cleanupMinutes", "capabilities.Recurrence.enabled",
  "bookingRules.minNoticeMinutes", "diary.slotIntervalMinutes", "terminology.*"]`.
* Overrides are stored in `KB_TenantTemplateOverrides` (path → JSON value) and a business's own
  wording in `KB_TenantTerminology` (ADR-033). An override is accepted only if the pinned version lists
  the path, and the template with every override applied still passes the validator. Terms resolve
  business → industry → template → platform resources, in the requested culture, then in the default
  culture.
* Overrides can **restrict or tune** behaviour; they can never bypass security, tenant
  isolation, data integrity or entitlements (spec §10). A business cannot switch on a
  capability its plan does not include.

---

## 6. Versioning and compatibility

* **Immutable publishing**: once `Status = Published`, a version's rows cannot be updated
  (procedures refuse, error 50410; a guard trigger backs this up).
* **Tenants pin a version** (`KB_Tenants.TemplateVersionId`). New versions don't change
  existing tenants automatically. `KB_SP_Tenant_ApplyTemplate` pins the industry's current version and
  copies the template's fields into the business's custom fields, never removing existing fields or
  values. (The upgrade compatibility report below arrives with the platform admin screens.)
* **Platform templates** are files named `<code>.v<version>.json` in `database/seed/templates`. The
  migration runner imports and publishes each one; an unchanged published version is skipped and a
  changed one stops the update, so a change always needs a new version number.
* **Appointments are self-contained**: they store their durations, buffers, prices, statuses
  and allocations at booking time, so no template change can corrupt existing appointments
  (spec §13).
* **Compatibility rules for upgrading a tenant from version N to N+1**:
  * Removing a field definition archives it for the tenant (values kept, field hidden).
  * Changing a field's type is not allowed within a template; create a new field key.
  * Disabling a capability that the tenant has data for (e.g. recurrence rules exist) is
    allowed; existing data stays readable, new use is blocked, and the upgrade report lists the
    affected records.
  * Removing a sub-status that existing appointments use maps them to their base status label
    for display only.
  * Terminology and translations can always change.
* `schemaVersion` changes (1.0 → 1.1) are additive; the importer supports all minor versions of
  the current major version. A major change requires a migration script for stored templates.

---

## 7. The 12 initial categories as configuration

Every category is a combination of existing capabilities (template codes are indicative).

| # | Category | Template code | Column type | Key capabilities |
|---|---|---|---|---|
| 1 | Salon & Treatment | `salon.treatment` | Staff | StaffAllocation, MultipleServices, Buffers, Deposits, Recurrence, CustomerHistory, ServiceRecipients (optional, for dog groomers: `Pet`) |
| 2 | Healthcare & Clinical | `health.clinical` | Staff | StaffAllocation, ResourceAllocation (`TreatmentRoom`), LinkedAppointments (FollowUp), ConfidentialDetails, ServiceRecipients (`Patient`/`Animal` for vets) |
| 3 | Therapy & Counselling | `therapy.counselling` | Staff | StaffAllocation, Recurrence, ConfidentialDetails, OnlineMeetings, SessionPackages |
| 4 | Personal Training & Coaching | `coaching.personal` | Staff | StaffAllocation, Recurrence, SessionPackages, GroupSessions (small, max 6), CustomerPremises (optional location) |
| 5 | Classes & Group Sessions | `classes.group` | Resource or Staff | GroupSessions, Recurrence, WaitingList, AttendanceTracking, StaffAllocation (instructor), ResourceAllocation (`Studio`) |
| 6 | Education & Lessons | `education.lessons` | Staff | StaffAllocation, Recurrence, SessionPackages, SchedulePeriods (terms), ServiceRecipients (`Student`), CustomerPremises (driving pick-up address) |
| 7 | Professional Consultations | `professional.consultation` | Staff | StaffAllocation, OnlineMeetings, LinkedAppointments, ConfidentialDetails |
| 8 | Mobile & On-site Services | `mobile.onsite` | Staff | StaffAllocation, CustomerPremises, TravelBuffer, ServiceAreas, VariableDuration, JobStages |
| 9 | Workshop & Repairs | `workshop.repairs` | Resource (`Bay`) or Staff | StaffAllocation, ResourceAllocation (`Bay`, `Equipment`), VariableDuration, JobStages (`AwaitingParts`, `ReadyForCollection`), LinkedAppointments (Collection), ServiceRecipients (`Vehicle`/`Device`) |
| 10 | Property & Viewings | `property.viewings` | Staff | StaffAllocation, CustomerPremises (property address), TravelBuffer, GroupSessions (multiple attendees), ServiceRecipients (`Property`) |
| 11 | Studio & Creative Sessions | `studio.creative` | Resource | ResourceAllocation (`Studio`, `Equipment`), StaffAllocation (Optional), Buffers, VariableDuration, TimeBasedPricing, Deposits |
| 12 | Fittings & Personal Appointments | `fittings.personal` | Staff | StaffAllocation, ResourceAllocation (`FittingRoom`, optional), LinkedAppointments (repeat fittings), CustomerHistory, custom fields for preferences |

Phase 2 built two of them (Salon and Education) to prove the loader; Phase 7 built the other ten.

### 7.1 As built (Phase 7)

All 12 are in `database/seed/templates/` and are published by `Booker.DbMigrate`. Differences from the
indicative table above:

| Template | Column type | Notes |
|---|---|---|
| `salon.treatment` | Staff | No `ServiceRecipients` yet (dog groomers rename terms); otherwise as above |
| `health.clinical` | Staff | `TreatmentRoom` required for every default service; `ServiceRecipients` `Patient` (optional, a vet renames it); Recurrence weekly/fortnightly; follow-up in 14 days; administrative fields only (ADR-059) |
| `therapy.counselling` | Staff | 50-minute sessions on a 10-minute grid, 10-minute buffer; session format field (in person, online, telephone) |
| `coaching.personal` | Staff | Group sessions default 4, max 6; small group session service; `Participants` public step |
| `classes.group` | Resource (`Studio`) | Classes need an instructor and a studio room; capacity 12–20; packages for class passes |
| `education.lessons` | Staff | Unchanged from Phase 2 |
| `professional.consultation` | Staff | 15-minute wrap-up buffer, not shown in the diary; meeting format and agenda fields |
| `mobile.onsite` | Staff | Address required; travel time per service area (30 minutes by default); 30–480 minutes in 30-minute steps; stages `OnTheWay`, `OnSite`, `AwaitingParts`, `ReturnVisitNeeded`; online bookings start as Pending; follow-up visits |
| `workshop.repairs` | Resource (`Bay`) | Technician and bay required, `Equipment` (pooled) for inspections; stages `AwaitingApproval`, `AwaitingParts`, `ReadyForCollection`; recipient `Item` with make, model and registration or serial number |
| `property.viewings` | Staff | Address optional (the property is the recipient `Property`); fixed 15-minute travel; open house for up to 10 |
| `studio.creative` | Resource (`Studio`, `Equipment`) | Optional operator; 60–720 minutes in 30-minute steps; priced per hour; 30-minute turnaround; deposits off until set |
| `fittings.personal` | Staff | `FittingRoom` optional (booked when free, never blocks); follow-up and collection links; event date, measurements and preferences |

`SeedTemplateTests` checks that the 12 files validate against the seeded categories and industries, that each
category has exactly one template, that every seeded industry is in the template of its own category, and that
each template enables the key capabilities in the table above.

---

## 8. Example: Salon & Treatment (abridged)

```json
{
  "schemaVersion": "1.0",
  "template": { "code": "salon.treatment", "version": 1, "category": "SalonTreatment",
                "industries": ["Hairdressers", "Barbers", "NailSalons", "BeautyTherapists",
                               "MassageTherapists", "TattooStudios", "DogGroomers", "AestheticClinics"] },
  "diary": { "defaultView": "Day", "columnType": "Staff", "defaultDurationMinutes": 30,
             "slotIntervalMinutes": 15, "dayStartLocal": "08:00", "dayEndLocal": "20:00",
             "mobileDefaultView": "Agenda" },
  "capabilities": {
    "StaffAllocation":  { "enabled": true, "mode": "Required", "allowAnyStaff": true },
    "MultipleServices": { "enabled": true, "maxServicesPerBooking": 3 },
    "Buffers":          { "enabled": true, "preparationMinutes": 0, "cleanupMinutes": 5 },
    "Deposits":         { "enabled": true, "defaultMode": "None" },
    "Recurrence":       { "enabled": true, "allowedFrequencies": ["Weekly", "Fortnightly", "Monthly"] },
    "CustomerHistory":  { "enabled": true }
  },
  "publicBooking": { "steps": ["Service", "Staff", "DateTime", "Details", "Review"] },
  "terminology": {
    "en-GB": { "Term.Appointment": ["Appointment", "Appointments"], "Term.Customer": ["Client", "Clients"],
               "Term.Staff": ["Stylist", "Stylists"], "Term.Service": ["Treatment", "Treatments"],
               "Term.Location": ["Salon", "Salons"] },
    "fr-FR": { "Term.Appointment": ["Rendez-vous", "Rendez-vous"], "Term.Customer": ["Client", "Clients"],
               "Term.Staff": ["Coiffeur", "Coiffeurs"], "Term.Service": ["Prestation", "Prestations"],
               "Term.Location": ["Salon", "Salons"] }
  },
  "overridable": ["capabilities.Buffers.cleanupMinutes", "diary.slotIntervalMinutes",
                  "bookingRules.minNoticeMinutes", "terminology.*"]
}
```

Industries in the same category can override terminology (for example Barbers: `Term.Staff` =
"Barber"/"Barbier"; Dog groomers: enable `ServiceRecipients` with `Pet`) through
industry-scope rows, without a separate template.

---

## 9. Critical acceptance test: Private Music Rehearsal Rooms

This complete template shows that a new industry needs **only configuration**. It is the file
Phase 14 will add as `/database/seed/templates/studio.music-rehearsal.v1.json`.

```json
{
  "$schema": "https://www.keybooker.com/schemas/template/1.0/template.schema.json",
  "schemaVersion": "1.0",
  "template": { "code": "studio.music-rehearsal", "version": 1,
                "category": "StudioCreative", "industries": ["MusicRehearsalRooms"] },
  "diary": { "defaultView": "Day", "columnType": "Resource", "defaultDurationMinutes": 120,
             "slotIntervalMinutes": 30, "dayStartLocal": "10:00", "dayEndLocal": "23:30",
             "mobileDefaultView": "Day" },
  "capabilities": {
    "ResourceAllocation": { "enabled": true, "mode": "Required",
                            "resourceTypeKeys": ["RehearsalRoom"], "allowAnyResource": true },
    "StaffAllocation":    { "enabled": true, "mode": "Optional", "allowAnyStaff": false },
    "VariableDuration":   { "enabled": true, "minMinutes": 60, "maxMinutes": 480,
                            "stepMinutes": 30, "customerSelectable": true },
    "TimeBasedPricing":   { "enabled": true, "unitMinutes": 60, "roundUp": true },
    "Buffers":            { "enabled": true, "preparationMinutes": 0, "cleanupMinutes": 15,
                            "showInDiary": true },
    "Recurrence":         { "enabled": true, "allowedFrequencies": ["Weekly", "Fortnightly"],
                            "maxOccurrences": 26, "horizonWeeks": 12 },
    "Deposits":           { "enabled": true, "defaultMode": "None" },
    "CustomerHistory":    { "enabled": true }
  },
  "bookingRules": { "minNoticeMinutes": 60, "maxAdvanceDays": 120,
                    "cancellationNoticeMinutes": 2880, "defaultInitialStatus": "Confirmed",
                    "publicInitialStatus": "Confirmed" },
  "resourceTypes": [ { "key": "RehearsalRoom", "pooled": false, "defaultCapacity": 5 } ],
  "defaultServices": [
    { "key": "RoomHire", "durationMinutes": 120, "pricingMode": "PerHour", "price": null,
      "preparationMinutes": 0, "cleanupMinutes": 15, "capacity": 1,
      "requirements": [ { "kind": "Resource", "resourceTypeKey": "RehearsalRoom", "quantity": 1 } ] }
  ],
  "fields": [
    { "key": "BandName", "entity": "Appointment", "type": "Text", "required": false,
      "maxLength": 100, "showInDiary": true, "showInPublicBooking": true, "sortOrder": 10 },
    { "key": "Musicians", "entity": "Appointment", "type": "Number", "required": true,
      "min": 1, "max": 20, "countsAsAttendees": true, "showInDiary": false, "showInPublicBooking": true, "sortOrder": 20 },
    { "key": "BacklineRequired", "entity": "Appointment", "type": "Boolean", "required": false,
      "showInDiary": true, "showInPublicBooking": true, "sortOrder": 30 }
  ],
  "statuses": [],
  "publicBooking": { "steps": ["Resource", "Duration", "DateTime", "Details", "Review"] },
  "display": { "appointmentLabel": ["field:BandName", "customer"],
               "tooltipFields": ["field:Musicians", "field:BacklineRequired"],
               "colourBy": "Resource" },
  "terminology": {
    "en-GB": { "Term.Appointment": ["Session", "Sessions"], "Term.Customer": ["Musician", "Musicians"],
               "Term.Staff": ["Engineer", "Engineers"], "Term.Service": ["Booking type", "Booking types"],
               "Term.Resource": ["Room", "Rooms"], "Term.Location": ["Venue", "Venues"],
               "Term.ResourceType.RehearsalRoom": ["Rehearsal room", "Rehearsal rooms"] },
    "fr-FR": { "Term.Appointment": ["Séance", "Séances"], "Term.Customer": ["Musicien", "Musiciens"],
               "Term.Staff": ["Ingénieur du son", "Ingénieurs du son"],
               "Term.Service": ["Type de réservation", "Types de réservation"],
               "Term.Resource": ["Salle", "Salles"], "Term.Location": ["Lieu", "Lieux"],
               "Term.ResourceType.RehearsalRoom": ["Salle de répétition", "Salles de répétition"] }
  },
  "translations": {
    "en-GB": { "Template.Name": "Music rehearsal rooms",
               "Service.RoomHire.Name": "Room hire", "Field.BandName.Label": "Band name",
               "Field.Musicians.Label": "Number of musicians", "Field.BacklineRequired.Label": "Backline required" },
    "fr-FR": { "Template.Name": "Salles de répétition",
               "Service.RoomHire.Name": "Location de salle", "Field.BandName.Label": "Nom du groupe",
               "Field.Musicians.Label": "Nombre de musiciens", "Field.BacklineRequired.Label": "Backline nécessaire" }
  },
  "overridable": ["capabilities.Buffers.cleanupMinutes", "capabilities.VariableDuration.maxMinutes",
                  "bookingRules.minNoticeMinutes", "bookingRules.cancellationNoticeMinutes",
                  "diary.dayStartLocal", "diary.dayEndLocal", "terminology.*"]
}
```

**How each requirement is satisfied at runtime by generic code:**

1. The business adds rooms in the generic Resources screen (labelled "Rooms" by terminology)
   with capacity 4, 6 and 10, and sets a per-room hourly rate in `KB_ServiceResources.PriceOverride`.
2. The diary shows rooms as columns because `columnType = Resource`.
3. A public booking walks Resource → Duration → DateTime. `IAvailabilityService` uses the room's
   (or location's) hours and existing allocations, including 15-minute cleanup.
4. `IBookingPricingService` computes `rate(room) × ceil(duration / 60)`.
5. The `Musicians` field is validated generically against the selected room's capacity through
   the generic rule "an Appointment Number field marked as attendee count must not exceed the
   resource capacity" (field flag `countsAsAttendees`, a generic field option in schema 1.0).
6. `KB_SP_Appointment_Create` locks the room row and rejects overlapping sessions.
7. Weekly band rehearsals use the generic recurrence service.

**Files changed for this industry:** the template JSON in `database/seed/templates` (the migration
runner validates and publishes it), one row each for the industry and its EN/FR names in
`database/seed/005_Industries.sql` (industry and category names are platform data, not template
data, because several templates can serve one industry over time), and optional marketing translations. No booking engine, appointment controller,
CRUD service, availability, conflict detection, generic appointment procedure, diary JavaScript
or appointment schema change. If Phase 14 finds otherwise, the test has failed and the missing
generic capability must be designed under spec §42.

> Note: `countsAsAttendees` (item 5) is a generic field flag added to schema 1.0 specifically
> so that rooms with different capacities can be enforced without industry logic. It is part
> of the Phase 2 schema and the Phase 4 engine.
