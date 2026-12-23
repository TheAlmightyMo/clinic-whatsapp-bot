# Deployment

Not a spec file. Operational notes for running this bot for a real clinic, written as
they are learned. The spec files in the repo root remain the source of truth for
behaviour.

## Configuration

Everything below is set with `dotnet user-secrets` (development) or environment variables
(deployed). No secret belongs in a committed file.

| Key | What it is |
|---|---|
| `ConnectionStrings:Postgres` | PostgreSQL connection string |
| `WhatsApp:AccessToken` | Graph API token for the sending number |
| `WhatsApp:PhoneNumberId` | the clinic's WhatsApp phone number id |
| `WhatsApp:AppSecret` | used to verify the webhook signature; a request that fails it is 401 |
| `WhatsApp:VerifyToken` | the webhook verification challenge |
| `Llm:ApiKey` | the extractor/composer key (Gemini or Anthropic) |
| `Bot:Interpreter` | `rules`, `llm`, `claude` or `gemini` |
| `Bot:ClinicSlug` | which clinic row this instance serves |
| `Bot:NotifyClinicNumber` | the clinic's OWN WhatsApp number, told about bookings and handoffs. Empty disables it |
| `Google:*` | service-account credentials and the shared calendar id |

## The 24-hour window: read this before promising a clinic anything

The WhatsApp Cloud API only allows **free-form** messages to someone who has messaged the
business within the last **24 hours** (the customer service window). Outside it, Meta
rejects the send — error **131047**, "re-engagement message" — and the only way through is
a **pre-approved message template**.

Every message this bot sends today is free-form. Inside a conversation that is fine: the
patient has just written, so the window is open, and the whole booking flow works. These
do **not** live inside that window:

- **The clinic notification** (`Bot:NotifyClinicNumber`). The clinic's own number has
  almost never messaged the bot, so this is refused unless someone at the clinic has
  written to it in the last 24 hours. It is built, tested and off by default for exactly
  this reason. The failure is logged and never charged to the patient's booking.
- **Appointment reminders.** A reminder is due `starts_at - reminder_offset_minutes`,
  which at the spec default of 1440 is a day before the visit — long after the patient's
  last message. For a real clinic this path needs a template.
- **Review requests.** Sent after the appointment ends, so the same applies.

### Required before a paying client

All three — **appointment reminders, review requests and the clinic notification** — are
blocked on approved templates. Until then they work in testing and not in production.
**Do not demonstrate any of the three as finished**, and do not let a proposal imply they
are.

1. Create and submit **utility** templates for the reminder, the review request and the
   clinic notification. Approval is not instant; allow for a rejection and a rewrite.
2. Templates take positional or named parameters, so the body has to be split into a
   fixed template plus variables. The wording lives in `BotMessages`; the templates must
   be kept in step with it, or the clinic gets one wording in conversation and another
   out of it.
3. `IWhatsAppSender` currently sends text, interactive button and interactive list
   messages. A template is a fourth payload shape and needs adding to
   `WhatsAppPayload.Build`, not just a different body string.
4. Until that is done, state plainly to the clinic which of the three are not live.

Nothing in the booking conversation itself is affected: a patient who writes gets a
greeting, a card, slots, a summary, a confirmation and a cancellation, all inside the
open window.

## Operational notes

- The webhook returns 200 for any validly signed request, even when processing fails, so
  Meta does not retry into a loop. An invalid signature is 401.
- The bot replies to a sender with no phone number (Meta's new privacy identity) using
  `recipient` with the business-scoped user id; a sender with a phone uses `to`.
- Background workers sweep every 30 seconds: inbound queue, reminders, review requests,
  and the calendar (create, delete and a bounded retry of failures).
- A demo clinic is seeded only when `IsDemo` is set and the demo bookings are absent. The
  seeder refuses to place a booking on a closed day or outside working hours.
