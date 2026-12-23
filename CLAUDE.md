# clinic-whatsapp-bot

A two-day demo: a WhatsApp booking bot for a fictional dental clinic in Dubai.
The spec files in the repo root are the source of truth. Never edit them and
never invent endpoints, tables or columns they do not contain. If something is
missing, or two files disagree, stop and ask.

Read order: SRS.md, CONSTITUTION.md, ARCHITECTURE.md, DATA_MODEL.md,
API_CONTRACT.md, CONVERSATION_SPEC.md, DEMO_SCRIPT.md.

Rules that cannot be broken:
- Official WhatsApp Cloud API only. No Baileys, whatsapp-web.js or browser automation.
- No secret in code, config, commits or chat. dotnet user-secrets and env vars only.
- Every outbound message goes through IWhatsAppSender.
- The webhook verifies, logs, queues and returns 200. Nothing else. Always return 200 for any
  request with a valid signature, even if internal processing fails. A request with an
  invalid signature did not come from Meta and returns 401.
- State changes happen only inside ConversationStateMachine, and are logged.
- UTC in the database, clinic timezone only in presentation, never DateTime.Now.
- Patient-facing text lives only in BotMessages (ar/en).
- No medical advice: hand off to the team.
- Code, comments and identifiers in English. Package versions pinned.
- dotnet build and dotnet test green before any commit.

Known gap, deliberately left for the first paying client: the double-booking guard is a
partial unique index on (clinic_id, starts_at) for booked rows, so it catches two
bookings at the SAME start instant but not an overlap at a different start — a 60-minute
treatment at 11:00 against a 30-minute one at 11:30. The application pre-check in
ConversationStateMachine covers the normal path; closing the gap properly means a
PostgreSQL exclusion constraint over a tstzrange, which is a bigger change than the
demo needs. Do not "fix" it with application-side locking.

Prefer making the wrong thing impossible to testing that it does not happen. Three rules
are structural now and should stay that way: every state change of a turn is committed at
one point above the send loop, so no reply can assert something uncommitted; a patient's
previous appointment is released in that same commit, so two live bookings cannot exist
between two writes; and `booking_number` comes from a database sequence, so two bookings
written at the same instant cannot be given the same number. When a rule can be moved
from discipline into structure, move it.

The invariants live in `ConversationInvariants` and are checked after every action of
every random walk (`ConversationModelTests`), against the database rather than a returned
object — both of the serious bugs were invisible in the return value and obvious in the
row. Add to the invariants rather than only adding scenarios: a scenario covers what
someone thought of, and neither of those bugs was.

**Random is not enough: the generator has to be able to reach the rare path.** A booking
takes four specific actions in order, so under a flat distribution a walk almost never
reaches a SECOND booking — which is where the bug was. The first flat run found nothing.
Weighting the booking chain up found it at seed 9 in about thirty seconds. The weights
are in `ConversationModelTests.Actions` with the reasoning beside them; keep them, and
weight any new chain that needs several steps to reach.

### Measured, not claimed

The honest answer to "are the edge cases handled" is a measurement:

| Run | Turns | Result |
|---|---|---|
| Before the release fix | 19,200 (1,200 walks x 16 actions) | **1 invariant broken: I1**, 4 holding |
| After | 19,200 | 0 broken, 4 holding |

The fifth, **I5 (two live bookings never overlap), is known-open**: the unique index keys
on the start instant, so a 60-minute treatment at 11:00 and a 30-minute one at 11:30 both
stand. It is listed in `ConversationModelTests.KnownOpen` with that reason, so it is
visible rather than tolerated, and removing it from that list is what turns a fix green.
No walk has reached it yet, so it is unproven in both directions.

Re-run with `CLINICBOT_WALK_SEQUENCES=1200 dotnet test --filter Random_walks`; the suite
itself runs 120 walks to stay quick. Quote the number, not the adjective.

A test proves the code does what was decided. It does not prove the decision was right.
So when a new finding contradicts a passing test, re-examine the decision, not the
finding. Do not treat the test as the answer and the report as the mistake.

This is not hypothetical. The three offered slots were asserted to be the only bookable
times, on a decision made to stop the bot confirming a time nobody accepted. The
assertion held, the suite stayed green, and the bot told patients that free slots were
unavailable until a finding contradicted the test. The decision was wrong, the test was
faithful to it, and being green is what kept it alive.
