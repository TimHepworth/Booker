# New industry acceptance test: Private Music Rehearsal Rooms

_Phase 14, 21 Dec 2026. Spec "PHASE 14: NEW INDUSTRY ACCEPTANCE TEST"; DEVELOPMENT_PLAN Phase 14;
TEMPLATE_SCHEMA §9; ARCHITECTURE §8.1._

**Result: passed.** The industry was added by configuration alone. The booking engine, appointment controllers,
CRUD services, availability, conflict detection, generic appointment procedures, diary JavaScript and appointment
schema are unchanged. No generic capability was missing, so no engine change or refreeze was needed.

## Files changed to add the industry

The industry was one commit on the phase branch, "Add the Private Music Rehearsal Rooms industry (configuration
only)", which changed exactly these files. On `main` it is part of the squash-merged Phase 14 commit, together with
the phase's tests and documentation:

| File | Change | Kind |
|---|---|---|
| `database/seed/templates/studio.music-rehearsal.v1.json` | New template `studio.music-rehearsal` v1 in category StudioCreative, for industry MusicRehearsalRooms: rooms as diary columns, required room allocation, optional staff, variable duration 1–8 h in 30-minute steps, hourly pricing, 15-minute cleanup buffer, weekly and fortnightly recurrence, three appointment fields (BandName, Musicians as the attendee count, BacklineRequired), public booking steps, English and French terminology and translations | Template |
| `database/seed/005_Industries.sql` | Industry row 1105 `MusicRehearsalRooms` under category 11 (Studio and creative), and its English and French names | Industry definition and seed data |

The migration runner validates and publishes the template on deployment (`Booker.DbMigrate`); publishing makes the
industry selectable. A platform administrator can also upload the same file on `/admin/templates` (Phase 13) with no
deployment at all.

`NewIndustryAdditionTests` (architecture) finds this commit in git history and fails if it touched any file outside
template files, seed scripts and translation resources, or any file not listed in the table above. Paths under
`tests/` and `docs/` are left out of that comparison (ADR-097).

## How each requirement is met

| Requirement (spec) | Configuration | Generic code that does it | Proved by |
|---|---|---|---|
| Customers book rehearsal rooms | `ResourceAllocation` Required, resource type `RehearsalRoom`, diary `columnType: Resource` | Resource allocation, diary columns | `MusicRehearsalRoomsTests`, `Phase14RehearsalRoomsTests` |
| Rooms have different capacities | Rooms created with capacity 4, 6 and 10; `Musicians` field with `countsAsAttendees` | Attendee-count rule in the planner; rooms too small are not offered | `Rooms_have_their_own_capacity_and_hourly_rate…` |
| Rooms have different prices | `TimeBasedPricing` (60-minute unit, rounded up); per-room rate in `KB_ServiceResources.PriceOverride` | `BookingPricingService` | Same test: 15, 25 and 40 an hour |
| Configurable durations | `VariableDuration` 60–480 minutes, 30-minute steps, customer selectable | Planner and public Duration step | Same test; the browser test sees 15 lengths |
| Staff allocation is optional | `StaffAllocation` Optional; `RoomWithEngineer` asks for staff | Optional staff requirements | `Staff_are_optional…` |
| Setup/cleanup buffers | `Buffers` with 15 minutes cleanup | Allocation blocks; diary buffer | `A_room_is_never_double_booked…`; the browser sees the buffer |
| Recurring bookings | `Recurrence` Weekly and Fortnightly, up to 26 | `RecurrenceService` | `A_band_books_a_weekly_or_fortnightly_rehearsal…` |
| Room conflicts prevented | None needed | Planner check and the authoritative SQL check in `KB_SP_Appointment_Create` | Six bands racing for one room: one booked |
| Online booking | `publicBooking.steps` Service, Resource, Duration, DateTime, Details, Review | `PublicBookingService` and booking page | `Musicians_book_a_room_online…`; browser test |
| English/French terminology | Template `terminology` (Session/Séance, Room/Salle, Musician/Musicien, Engineer/Ingénieur du son) and `translations` | `TerminologyService` | Configuration test; browser test in French |
| Light/dark themes | None needed | Shared theme tokens | Browser test in light and dark with axe |

The catalogue-wide tests (`IndustryCatalogueTests`, `PublicBookingTests`, `SeedTemplateTests`) now include the new
template automatically or by one data row.

## Findings

None of these needed a core change. They are recorded for later phases.

1. **Diary cards do not yet use `display.appointmentLabel` or fields marked `showInDiary`.** The card shows the time,
   customer and service; the band name is stored but not on the card. This applies to every template, not only this
   one, and the spec's Phase 14 requirements do not depend on it. It is a generic presentation feature for the diary.
2. **Optional staff means the engine books without staff when none is free.** With `StaffAllocation` Optional, the
   "Room with sound engineer" booking type is booked without an engineer if the engineer is busy and nobody was
   named. Naming the engineer makes the engineer required (refused when busy). The engineer is never double booked.
   This is how the Phase 4 engine treats Optional (`BookingRequirements`, `ResourceAllocationService`), now written into TEMPLATE_SCHEMA §2; a business that always wants an engineer
   for that booking type can switch staff allocation to Required.
3. **A named room that is too small is refused as unavailable** (`Booking.ResourceUnavailable`), because the
   allocator never considers a room below the band size. The attendee-count check after allocation
   (`Booking.TooManyAttendees`) applies where no room is involved.
4. **Test helpers had to fill required fields generically.** This template is the first with a required
   appointment field. The catalogue-wide tests now supply a value for any required field from its type and limits
   (`RequiredFields` in the integration tests), so the next industry with required fields needs no test change.
5. `SeedTemplateTests` listed the 12 template files by name and required exactly one template per category. It
   now reads the folder and requires at least one template per category, so a second template in a category (as
   here) is allowed.
