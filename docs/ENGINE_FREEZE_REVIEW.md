# Booking engine freeze review (Phase 4)

_Date: 21 Dec 2026_

DEVELOPMENT_PLAN Phase 4 asks for every business category (spec §12) and the rehearsal-rooms
example (TEMPLATE_SCHEMA §6) to be walked through the requirement model, on paper and in tests,
before the engine is frozen. Any missing generic capability had to be added before the freeze.

The tests are in `tests/Booker.UnitTests/EngineFreezeReviewTests.cs`. Each category is written only
as a `BookingConfiguration`, its services and requirements, and the staff and resource calendars.
Each one is booked through `BookingPlanner.PlanAt`, the same code the booking and availability
services use. A second booking at the same time is then tried, to check that exclusive staff and
resources are refused. A category that needed code of its own could not be written in that file.

## Walk-through

| # | Category | Requirements generated | Capabilities used | Result |
|---|---|---|---|---|
| 8 | Availability probe: `FindSlotsAsync` with no attendees prepares the request as a probe (`BookingPlanner.PrepareAsync(probe)`), which needs no customer (`BookingRulesService.Capacity(probe)`), address or field answers; fields given are still validated. Bookings are never probes. | ADR-062 | Unit test; `PublicBookingTests` across the 12 templates; `EngineFreezeReviewTests` and all engine tests unchanged and passing |
| 1 | Salon & treatment | Staff (one stylist for every service); a colour holds the stylist 0–30 and 70–90 minutes, freeing them while it develops | StaffAllocation, MultipleServices, Buffers, Deposits | Fits. Needed **requirement offsets** (added) |
| 2 | Healthcare & clinical | Staff + Resource (treatment room) | StaffAllocation, ResourceAllocation, ConfidentialDetails, LinkedAppointments | Fits |
| 3 | Therapy & counselling | Staff; no location for online sessions | StaffAllocation, Recurrence, OnlineMeetings, SessionPackages | Fits |
| 4 | Personal training & coaching | Staff + attendees (small group, capacity 4) | StaffAllocation, GroupSessions | Fits |
| 5 | Classes & group sessions | Staff + Resource (studio space with a participant capacity) + attendees | StaffAllocation, ResourceAllocation, GroupSessions, WaitingList, AttendanceTracking | Fits |
| 6 | Education & lessons | Staff; variable lesson length; a student as service recipient | StaffAllocation, VariableDuration, ServiceRecipients, SchedulePeriods | Fits |
| 7 | Professional consultations | Staff, charged by the hour | StaffAllocation, TimeBasedPricing, OnlineMeetings | Fits |
| 8 | Mobile & on-site | Staff with travel before and after; the customer's address | StaffAllocation, CustomerPremises, TravelBuffer, VariableDuration, JobStages | Fits |
| 9 | Workshop & repairs | Staff + Resource (bay) + Resource (one unit of a shared equipment pool) | StaffAllocation, ResourceAllocation, Buffers, VariableDuration, JobStages | Fits. Needed **pooled resources counted in units** (built) |
| 10 | Property & viewings | Staff with travel; several attendees | StaffAllocation, GroupSessions, TravelBuffer, CustomerPremises | Fits |
| 11 | Studio & creative | Resource (room) + Resource (2 units of equipment); staff optional; set-up and clean-up | ResourceAllocation, StaffAllocation (Optional), Buffers, TimeBasedPricing, Deposits | Fits. Needed **per-resource prices** (added) |
| 12 | Fittings & personal | Staff + Resource (fitting room) | StaffAllocation, ResourceAllocation, CustomerHistory | Fits |
| — | Rehearsal rooms | Resource (room) only; no staff; musicians must fit the room | ResourceAllocation, TimeBasedPricing, Buffers, field `countsAsAttendees` | Fits. Needed **per-resource prices** and **attendee-count validation** (both added) |

Also covered by tests: two staff for one service (`Quantity = 2`), optional resources (used when
free, skipped when not), and a named room that is too small for the party.

## Generic capabilities added before the freeze

1. **Requirement offsets.** `KB_ServiceRequirements.OffsetMinutes` and `DurationMinutes` let a
   requirement hold staff or a resource for only part of a service (ADR-041).
2. **Per-resource and per-staff prices.** `KB_ServiceResources` (which resources a service can use,
   with an optional price or hourly rate each) and `KB_StaffServices.PriceOverride` (ADR-044).
3. **Attendee-count fields.** An appointment number field marked `countsAsAttendees` must fit the
   capacity of the space booked; "any room" skips rooms that are too small.
4. **Pooled resources.** Equipment pools hold several bookings at once, up to their capacity in
   units. Spaces that are not pooled hold one booking at a time; their capacity is the number of
   people (ADR-042).

## Not part of the Phase 4 engine (already planned, no engine change expected)

These are in the capability catalogue and fit the requirement model. Their behaviour is built in
Phase 6 (advanced booking) or later, on top of the frozen engine (built in Phase 6: see the change log below
for the four engine changes it needed):

* Recurrence (rules, exceptions, horizon), waiting lists, attendance, session packages, linked
  appointments, schedule periods: Phase 6.
* Service areas (matching a customer's postcode to mobile staff): Phase 6. Travel time is a fixed
  number of minutes until then (open question Q5).
* Confidential details and online meeting links are fields and visibility rules, not allocation.

## Change control from now on (spec §42)

A change to the engine (`src/Booker.Application/Booking`, `src/Booker.Domain/Booking`, the
appointment procedures and tables) needs:

1. an ADR explaining why the change is generic;
2. generic tests (unit and integration);
3. this review run again (`EngineFreezeReviewTests`) and still passing for every category;
4. a review of every modified engine file.

An architecture test (`Booking_engine_knows_nothing_of_subscriptions_industries_or_templates`)
fails if engine code mentions entitlements, plan names, industries or template identity.

## Change log

| Phase | Change | ADR | Checks |
|---|---|---|---|
| 9 | `BookingCommandContext` gains optional `FromStatusCode`, set by `AppointmentBookingService.SetStatusAsync` to the status before the change, so a guard can tell a confirmed reservation from other changes. Plans reach the engine only through the capability filter and `IBookingCommandGuard`. | ADR-069, ADR-070 | Unit test (`EntitlementUnitTests`), quota integration tests; `EngineFreezeReviewTests` unchanged and passing; architecture test now also forbids `Subscription` and the `Free` plan name in engine code |
| 6 | Several services can run side by side (`MultipleServices.sequential = false`): every service starts with the appointment, which lasts as long as the longest (`BookingRequirementBuilder.LengthMinutes`). Back to back stays the default. | ADR-056 | Unit test for both modes; `EngineFreezeReviewTests` unchanged and passing |
| 6 | Service areas: with `ServiceAreas` on and an address, `BookingPlanner.PrepareAsync` matches the longest postcode prefix, refuses an address outside every area (`Booking.OutsideServiceArea`) or a named staff member who doesn't cover it (`Booking.StaffOutsideArea`), limits the staff choice to the area, and uses the area's travel time when `TravelBuffer.source = PerServiceArea`. | ADR-056 | Integration test on and off (`AdvancedBookingTests`) |
| 6 | Resource combinations (`ResourceAllocation.allowCombinations`): when no single non-pooled space fits, the allocator tries configured combinations of one type, smallest first; the attendee-count check adds their capacities. | ADR-056 | Unit and integration tests on and off |
| 6 | Command guards also run on status changes (cancel, confirm, release), reservation confirm/release and attendee removal; `BookingCommandContext` gains `AppointmentAttendeeId` and `FreesCapacity`; `RemoveAttendeeAsync` runs in a transaction. Two guards are registered: package sessions are returned, and freed places are offered to the waiting list. | ADR-054, ADR-055, ADR-056 | Integration tests (package return on cancel, offers on attendee removal and cancellation) |
| 6 | `BookingSource.Recurrence` (already in the schema) is used for occurrences the horizon job creates with nobody acting; `IsStaffLike()` gives it staff allowances in `BookingRulesService`; `KB_SP_Appointment_Create` accepts it without a member. | ADR-053 | Horizon integration test; all engine tests unchanged and passing |
| 5 | `AppointmentBookingService.RescheduleAsync` takes optional `staffIds` and `resourceIds`, so a drag to another diary column moves the appointment to that staff member or resource. Without them it behaves exactly as before. | ADR-047 | Generic: no industry or template knowledge. `EngineFreezeReviewTests` and `BookingEngineTests` unchanged and passing; new `DiaryTests` cover the reassignment and its refusal |
