# Clinic WhatsApp Booking Bot

A WhatsApp appointment-booking bot for a dental clinic, in Arabic and English.
Patients message the clinic's own WhatsApp number and book, reschedule or cancel an
appointment in conversation — no menus, no app, no forms.

Built with **.NET 8**, **PostgreSQL** and the official **WhatsApp Cloud API**.

> This repository is a portfolio piece. It is here to show how the system is built and
> the decisions behind it, not as a product to deploy.

---

## What it does

- Understands free-text Arabic ("عايز احجز تنظيف أسنان يوم الأربعاء الساعة ٥ العصر")
  and replies with real availability
- Books, reschedules and cancels, and keeps the clinic's Google Calendar in step
- Answers prices, services, opening hours, location and insurance questions mid-booking
  without losing the booking in progress
- Hands off to a human for anything medical, and stays silent once a human owns the
  conversation
- Sends appointment reminders and post-visit review requests
- Ships with an RTL dashboard for the clinic: live conversations, bookings, and a reply box

## The parts worth looking at

**A pure state machine is the only thing that changes conversation state.**
`ConversationStateMachine` takes a turn and returns the next state plus the messages to
send. It has no database, no network and no clock of its own — the time is a parameter —
so every conversation path is testable without mocking anything.

**The language model is an extractor, never an author.**
It reads the patient's message and proposes a service and a time. It never writes a word
the patient sees. A separate composer may rephrase an already-approved message, and a
validator throws the result away if it states any price, time, service or number the
state machine did not supply. A model cannot invent an appointment here — not because it
is prompted not to, but because its output is discarded if it does.

**State changes are committed before any message claims them.**
One commit point sits above the send loop, so a confirmation cannot go out for a booking
that was not written. This came from a real bug: a patient was told
*"booking confirmed — SL-1004"* for a row the database had rejected.

**Correctness is measured, not asserted.**
Alongside the unit tests there is a generator that walks the conversation with weighted
random actions and checks invariants **against the database** after every step: one live
booking per patient, one per slot, no message claiming a state change that isn't stored,
no reminder or calendar event left on a cancelled booking.

> **19,200 turns** (1,200 walks × 16 actions): one invariant broken before the fix,
> zero after. 259 tests in total.

A fifth invariant — two bookings never overlapping in time — is recorded in the code as
deliberately open, with the reason, because the unique index is keyed on the start
instant and closing the gap properly needs an exclusion constraint.

## Design rules the code holds to

- Every outbound message goes through one sender interface
- The webhook verifies the signature, queues, and returns 200 — nothing else; an
  unsigned request is 401
- Patient-facing text lives in one file, in Arabic and English — never inline in logic
- UTC in the database, clinic timezone only at the edge
- No secret in code or config: user-secrets and environment variables only

## Layout

```
ClinicBot.Domain          state machine, booking/slot engine, message templates
ClinicBot.Infrastructure  EF Core, WhatsApp sender, queue, calendar, LLM clients
ClinicBot.Api             webhook, dashboard API, background workers
ClinicBot.Tests           unit, integration and generated model-based tests
```

Background workers handle the inbound queue, reminders, review requests, and calendar
sync with a bounded retry.

## Specification

The `*.md` files in the root are the specification the system was built against —
requirements, data model, API contract and the full conversation flow. They are the
source of truth for the behaviour; the code follows them.
