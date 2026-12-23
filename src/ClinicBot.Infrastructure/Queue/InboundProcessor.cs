using System.Text.Json;
using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Calendar;
using ClinicBot.Domain.Common;
using ClinicBot.Domain.Conversation;
using ClinicBot.Domain.Entities;
using ClinicBot.Domain.Enums;
using ClinicBot.Domain.Messaging;
using ClinicBot.Infrastructure.Persistence;
using ClinicBot.Infrastructure.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ClinicBot.Infrastructure.Queue;

/// <summary>
/// Persists one inbound message (ARCHITECTURE.md section 3 step 7) and, for a bot
/// conversation, runs it through the <see cref="ConversationStateMachine"/>:
/// interpret, transition, log conversation_events, and send the planned reply via
/// <see cref="IWhatsAppSender"/>. Idempotent on wa_message_id, so a re-delivered
/// webhook never produces a second reply. A handoff conversation stores the inbound
/// message and stays silent.
/// </summary>
public sealed class InboundProcessor
{
    private readonly AppDbContext _db;
    private readonly string? _clinicSlug;
    private readonly string? _phoneNumberId;
    private readonly IIntentInterpreter _interpreter;
    private readonly ConversationStateMachine _stateMachine;
    private readonly IWhatsAppSender _sender;
    private readonly IReplyComposer _composer;
    private readonly ICalendarService _calendar;
    private readonly SlotService _slots;
    private readonly string? _notifyClinicNumber;
    private readonly ILogger<InboundProcessor> _logger;

    public InboundProcessor(
        AppDbContext db,
        IOptions<BotOptions> bot,
        IOptions<WhatsAppOptions> whatsApp,
        IIntentInterpreter interpreter,
        ConversationStateMachine stateMachine,
        IWhatsAppSender sender,
        IReplyComposer composer,
        ICalendarService calendar,
        SlotService slots,
        ILogger<InboundProcessor> logger)
    {
        _db = db;
        _slots = slots;
        _notifyClinicNumber = bot.Value.NotifyClinicNumber;
        _clinicSlug = bot.Value.ClinicSlug;
        _phoneNumberId = whatsApp.Value.PhoneNumberId;
        _interpreter = interpreter;
        _stateMachine = stateMachine;
        _sender = sender;
        _composer = composer;
        _calendar = calendar;
        _logger = logger;
    }

    public async Task ProcessAsync(InboundMessage message, CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(_phoneNumberId) && message.PhoneNumberId != _phoneNumberId)
        {
            _logger.LogWarning("Inbound for a different phone_number_id; ignored");
            return;
        }

        var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.Slug == _clinicSlug, ct);
        if (clinic is null)
        {
            _logger.LogWarning("No clinic for slug '{Slug}'; inbound not persisted (seeder required)", _clinicSlug);
            return;
        }

        var now = DateTimeOffset.UtcNow.UtcDateTime;

        var patient = await _db.Patients
            .FirstOrDefaultAsync(p => p.ClinicId == clinic.Id && p.UserId == message.UserId, ct);
        var patientIsNew = patient is null;
        if (patient is null)
        {
            patient = new Patient
            {
                Id = UuidV7.NewGuid(), ClinicId = clinic.Id, UserId = message.UserId,
                WaId = message.WaId, Username = message.Username, ProfileName = message.ProfileName,
                PreferredLanguage = "ar", FirstSeenAt = now, LastSeenAt = now,
            };
            _db.Patients.Add(patient);
        }
        else
        {
            patient.LastSeenAt = now;
            if (message.WaId is not null) patient.WaId = message.WaId;
            if (message.Username is not null) patient.Username = message.Username;
            if (message.ProfileName is not null) patient.ProfileName = message.ProfileName;
        }

        var conversation = await _db.Conversations
            .FirstOrDefaultAsync(c => c.PatientId == patient.Id && c.Status != ConversationStatus.Closed, ct);
        if (conversation is null)
        {
            conversation = new Conversation
            {
                Id = UuidV7.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
                State = ConversationState.New, Language = "ar", Status = ConversationStatus.Bot,
                LastInboundAt = now, CreatedAt = now, UpdatedAt = now,
            };
            _db.Conversations.Add(conversation);
        }
        else
        {
            conversation.LastInboundAt = now;
            conversation.UpdatedAt = now;
        }

        // Idempotency (CONSTITUTION art. 5): a re-delivered message is stored once
        // and never replied to twice.
        if (await _db.Messages.AnyAsync(m => m.WaMessageId == message.WaMessageId, ct))
        {
            await SaveAsync(ct);
            return;
        }

        var language = LanguageDetector.Detect(message.Text, conversation.Language);
        if (patientIsNew)
        {
            patient.PreferredLanguage = language; // first message decides (section 2)
        }

        _db.Messages.Add(new Message
        {
            Id = UuidV7.NewGuid(), ConversationId = conversation.Id, Direction = MessageDirection.In,
            WaMessageId = message.WaMessageId, Type = message.Type, Body = message.Text,
            Payload = message.RawPayload, DeliveryStatus = DeliveryStatus.Delivered, SentBy = SentBy.Bot,
            CreatedAt = now,
        });

        // A conversation in handoff stores the message and stays silent (section 3.2).
        if (conversation.Status == ConversationStatus.Bot)
        {
            await RunBotAsync(conversation, patient, clinic, message, language, now, ct);
        }
        else
        {
            conversation.Language = language;
        }

        await SaveAsync(ct);
    }

    private async Task RunBotAsync(
        Conversation conversation, Patient patient, Clinic clinic,
        InboundMessage message, string language, DateTime now, CancellationToken ct)
    {
        var services = await _db.Services
            .Where(s => s.ClinicId == clinic.Id && s.IsActive)
            .OrderBy(s => s.SortOrder)
            .ToListAsync(ct);

        var workingHours = await _db.WorkingHours.Where(w => w.ClinicId == clinic.Id).ToListAsync(ct);

        // Context for the LLM extractor (ignored by the rule-based interpreter): the
        // last few turns, the clinic's hours, and today's date in clinic time.
        var recent = await _db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.Body != null)
            .OrderByDescending(m => m.CreatedAt)
            .Take(6)
            .Select(m => new { m.Direction, m.Body })
            .ToListAsync(ct);
        recent.Reverse();
        var recentLines = recent
            .Select(m => (m.Direction == MessageDirection.In ? "patient: " : "bot: ") + m.Body)
            .ToList();

        var keywords = services
            .Select(s => new ServiceKeyword(s.Code, s.NameAr, s.NameEn, s.PriceAmount, s.DurationMinutes))
            .ToList();
        var intent = await _interpreter.InterpretAsync(
            new InterpretRequest(
                message.Text ?? string.Empty, message.ReplyId, language, conversation.State, keywords,
                clinic.AcceptedInsurers,
                RecentMessages: recentLines,
                ClinicName: clinic.NameEn,
                HoursSummary: HoursSummary(workingHours),
                Timezone: clinic.Timezone,
                Today: ClinicToday(clinic)),
            ct);

        var booked = await _db.Appointments
            .Where(a => a.ClinicId == clinic.Id && a.Status == AppointmentStatus.Booked && a.StartsAt >= now)
            .Select(a => new BookedSlot(a.StartsAt, a.EndsAt))
            .ToListAsync(ct);

        // The patient's own live booking: THIS sender, confirmed and still upcoming,
        // earliest first. Never a cancelled or past row. Loaded every turn, because a
        // cancellation must act on it as well as "my appointment" reading it.
        NearestBooking? nearest = null;
        var liveBooking = await _db.Appointments
            .Where(a => a.PatientId == patient.Id && a.Status == AppointmentStatus.Booked && a.StartsAt >= now)
            .OrderBy(a => a.StartsAt)
            .FirstOrDefaultAsync(ct);
        if (liveBooking is not null)
        {
            var bookedService = services.FirstOrDefault(s => s.Id == liveBooking.ServiceId);
            nearest = new NearestBooking(
                liveBooking.BookingNumber, liveBooking.StartsAt,
                bookedService?.NameAr ?? string.Empty, bookedService?.NameEn ?? string.Empty);
        }

        // The extractor may carry a phone or a name the patient typed in any state
        // (instinct #1). A phone fills WaId only when the webhook gave none (the webhook
        // number is authoritative); a stated real name corrects the stored one. Both are
        // persisted with the turn below. Phone then becomes a required field like service
        // and time: if still missing, the confirmation step asks for it.
        if (intent.ProvidedPhone is { } providedPhone && string.IsNullOrEmpty(patient.WaId))
        {
            patient.WaId = providedPhone;
        }

        if (intent.ProvidedName is { } providedName && PatientNameRules.LooksLikeReal(providedName))
        {
            patient.ProfileName = providedName;
        }

        var turn = new ConversationTurn(
            conversation.State, conversation.Language, conversation.UnknownStreak,
            message.Type, intent, language, services, clinic,
            NearestAppointment: nearest,
            ReplyId: message.ReplyId,
            PendingServiceId: conversation.PendingServiceId,
            WorkingHours: workingHours,
            BookedSlots: booked,
            NowUtc: DateTimeOffset.UtcNow,
            SlotRound: conversation.SlotRound,
            OfferedSlots: ParseOfferedSlots(conversation.OfferedSlots),
            Text: message.Text,
            // Only greet by name when it looks real (instinct #4); else stay neutral.
            PatientName: PatientNameRules.LooksLikeReal(patient.ProfileName) ? patient.ProfileName : null,
            // No usable phone -> the confirm step asks for it (instinct #1/#2).
            PhoneMissing: string.IsNullOrEmpty(patient.WaId));

        var result = _stateMachine.Handle(turn);
        Apply(result);

        void Apply(TransitionResult applied)
        {
            conversation.State = applied.State;
            conversation.Status = applied.Status;
            conversation.HandoffReason = applied.HandoffReason;
            if (applied.HandoffReason is not null)
            {
                conversation.HandoffAt = now;
            }

            conversation.UnknownStreak = applied.UnknownStreak;
            if (applied.PendingServiceId is not null)
            {
                conversation.PendingServiceId = applied.PendingServiceId;
            }

            conversation.Language = applied.Language;
            conversation.UpdatedAt = now;

            if (applied.OfferedSlots is not null)
            {
                conversation.OfferedSlots = JsonSerializer.Serialize(applied.OfferedSlots);
                conversation.SlotRound = applied.SlotRound;
            }
        }

        // Releasing the previous appointment and writing the new one are ONE commit. A
        // reschedule that books first and releases afterwards leaves the patient holding
        // two live bookings, two held slots and two reminders in the gap — and if the
        // second half never runs, forever.
        var released = await ReleaseBookingAsync(result, liveBooking, now, ct);

        // T13: the machine decided to book; the appointment and its reminder are written
        // here and the booking_number comes back for the confirmation message.
        DraftBooking? draft = null;
        if (result.Booking is { } request)
        {
            draft = await CreateBookingAsync(conversation, patient, clinic, request, now, ct);
        }

        var events = AddEvents(conversation.Id, result, now);

        // ─── THE COMMIT POINT ───────────────────────────────────────────────────────
        // THE RULE (instinct): no message that asserts a state change may be sent before
        // that change is committed. Every state change of this turn — the conversation,
        // the booking, the cancellation, the events — is written HERE, above the send
        // loop, so the rule is structural rather than a thing each path remembers. A
        // confirmation sent first is how a patient ends up holding a booking number for a
        // row that was never saved, and they turn up for it.
        // If the commit fails we say NOTHING: silence is bad, but asserting something
        // that did not happen is worse, and the patient can retry.
        string? bookingNumber = null;
        var outcome = await CommitStateAsync(conversation.Id, ct);
        if (outcome is CommitOutcome.Failed || (outcome is CommitOutcome.SlotTaken && draft is null))
        {
            return; // nothing was written, so nothing may be claimed
        }

        if (outcome is CommitOutcome.SlotTaken)
        {
            // The slot went between reading availability and writing the row. Undo the
            // whole turn's writes — the release included, because the previous
            // appointment must stay live when the new one could not be made — and say so.
            var taken = result.Booking!;
            await WithdrawAsync(draft!, released, events, ct);
            draft = null;
            released = null;

            result = _stateMachine.SlotJustTaken(turn with
            {
                BookedSlots = booked.Append(new BookedSlot(taken.StartUtc, taken.EndUtc)).ToList(),
            });
            Apply(result);
            events = AddEvents(conversation.Id, result, now);
            _logger.LogWarning("Slot {Start:o} was taken while booking it; offered the next available", taken.StartUtc);

            if (await CommitStateAsync(conversation.Id, ct) is not CommitOutcome.Committed)
            {
                return;
            }
        }

        if (draft is not null)
        {
            bookingNumber = draft.Appointment.BookingNumber;
            await NotifyClinicOfBookingAsync(clinic, patient, services, draft.Appointment, ct);
        }

        // The calendar is an external call, so it cannot sit inside the transaction — but
        // it can sit right after it. A failure is recorded as Failed, which is what makes
        // the retry sweep able to see it; the cancellation itself stands regardless.
        if (released is { EventId: { Length: > 0 } eventId } releasedBooking)
        {
            var removal = await _calendar.DeleteEventAsync(eventId, ct);
            var row = await _db.Appointments.FirstOrDefaultAsync(a => a.Id == releasedBooking.AppointmentId, ct);
            if (row is not null)
            {
                if (removal.Success)
                {
                    row.GoogleEventId = null;
                    row.CalendarSync = CalendarSync.Synced;
                    row.CalendarError = null;
                }
                else
                {
                    row.CalendarSync = CalendarSync.Failed;
                    row.CalendarError = removal.Error;
                    _logger.LogWarning(
                        "Booking {Number} is cancelled but its calendar event remains; left for the retry sweep: {Error}",
                        releasedBooking.BookingNumber, removal.Error);
                }

                await CommitStateAsync(conversation.Id, ct);
            }
        }

        // A new handoff: tell the clinic, because the patient is about to be promised that
        // someone will reply. After the commit, like every other claim — the handed-off
        // state is silent afterwards, so this fires once, on the transition into it.
        if (result.HandoffReason is { } handedOff && turn.CurrentState != ConversationState.Handoff)
        {
            await NotifyClinicOfHandoffAsync(patient, handedOff, message.Text, ct);
        }

        // One turn sends one message, and never the same message twice in a row
        // (instinct #3). The state machine is the first guard; this is the hard one —
        // an exact repeat of the previous outbound is dropped rather than re-sent.
        var lastOutboundBody = await _db.Messages
            .Where(m => m.ConversationId == conversation.Id && m.Direction == MessageDirection.Out)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => m.Body)
            .FirstOrDefaultAsync(ct);

        // What the reply is allowed to say. The composer may reword these facts and
        // nothing else; an unfaithful result is discarded for the BotMessages wording.
        var facts = result.Facts;
        if (facts is not null && bookingNumber is not null)
        {
            facts = facts with { BookingNumber = bookingNumber };
        }

        var planIndex = -1;
        foreach (var planned in result.Plan.Messages)
        {
            planIndex++;
            var outbound = bookingNumber is null ? planned : WithBookingNumber(planned, bookingNumber);
            var (type, body) = Render(outbound);

            // Facts describe the PRIMARY reply only. A following message is a different
            // thing (the pre-visit instructions) and must be sent as written, or the
            // composer rewrites it into a second confirmation (instinct #8/#11).
            if (facts is not null && planIndex == 0 && !string.IsNullOrEmpty(body))
            {
                var composed = await _composer.ComposeAsync(facts, body, result.Language, ct);
                if (composed is not null)
                {
                    // The range line is a guarantee, not wording: without it the three
                    // buttons read as the whole of availability. If the composer dropped
                    // it, put it back rather than discarding an otherwise good reply.
                    if (facts.BookingRange is { Length: > 0 } range
                        && !composed.Contains(range, StringComparison.Ordinal))
                    {
                        composed = composed.TrimEnd() + "\n" + range;
                    }

                    outbound = WithBody(outbound, composed);
                    body = composed;
                }
                else
                {
                    // Either the model gave nothing (it logs its own failure) or the text
                    // was unfaithful to the facts and was discarded. Either way the
                    // approved wording goes out — worth seeing which, while testing.
                    _logger.LogInformation(
                        "Reply composer produced nothing usable for {Kind}; sending the approved wording", facts.Kind);
                }
            }

            // Never repeat the previous message — but never leave the turn silent either:
            // say something different instead of dropping the only reply (instinct #7).
            if (!string.IsNullOrEmpty(body) && body == lastOutboundBody)
            {
                if (result.Plan.Messages.Count > 1)
                {
                    _logger.LogInformation("Dropped a duplicate message from a multi-message turn");
                    continue;
                }

                body = BotMessages.Get("still_here", result.Language);
                outbound = new TextMessage(body);
                type = MessageType.Text;
                _logger.LogInformation("Planned reply repeated the previous one; sent the fallback instead");
            }

            lastOutboundBody = body;
            var stored = new Message
            {
                Id = UuidV7.NewGuid(), ConversationId = conversation.Id, Direction = MessageDirection.Out,
                Type = type, Body = body, DeliveryStatus = DeliveryStatus.Queued, SentBy = SentBy.Bot, CreatedAt = now,
            };
            _db.Messages.Add(stored);

            var send = await _sender.SendAsync(patient.UserId, patient.WaId, outbound, ct);
            if (send.Success)
            {
                stored.WaMessageId = send.WaMessageId;
                stored.DeliveryStatus = DeliveryStatus.Sent;
                conversation.LastOutboundAt = now;
            }
            else
            {
                stored.DeliveryStatus = DeliveryStatus.Failed;
                stored.ErrorCode = send.ErrorCode;
            }
        }
    }

    private enum CommitOutcome
    {
        Committed,

        /// <summary>The (clinic_id, starts_at) index refused the row: another patient won
        /// the slot. Recoverable — the turn can be replanned and still speak.</summary>
        SlotTaken,

        /// <summary>Nothing was written and nothing may be claimed.</summary>
        Failed,
    }

    /// <summary>
    /// Commits every state change this turn made, before a word is sent about any of
    /// them. Anything but <see cref="CommitOutcome.Committed"/> means nothing was written:
    /// the patient hears nothing and can try again, which is recoverable, where a
    /// confirmation for an uncommitted booking is not.
    /// </summary>
    private async Task<CommitOutcome> CommitStateAsync(Guid conversationId, CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
            return CommitOutcome.Committed;
        }
        catch (DbUpdateException ex) when (IsSlotRaceViolation(ex))
        {
            return CommitOutcome.SlotTaken;
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(
                ex, "Could not commit the state for conversation {Conversation}; said nothing rather than claiming it",
                conversationId);
            return CommitOutcome.Failed;
        }
    }

    /// <summary>An appointment released by this turn, and the calendar event that still
    /// has to go — after the commit, because an external call cannot sit inside it.</summary>
    private sealed record ReleasedBooking(Guid AppointmentId, string BookingNumber, string? EventId);

    /// <summary>
    /// Releases the appointment this turn ends: cancels the row and stops its reminder,
    /// in the same commit as whatever replaces it. Used both by an outright cancellation
    /// and by a reschedule, because they are the same act — the old time stops being held.
    /// </summary>
    private async Task<ReleasedBooking?> ReleaseBookingAsync(
        TransitionResult result, Appointment? liveBooking, DateTime now, CancellationToken ct)
    {
        if (result.CancelsBookingNumber is not { } number || liveBooking is null
            || liveBooking.BookingNumber != number)
        {
            return null;
        }

        liveBooking.Status = AppointmentStatus.Cancelled;
        liveBooking.UpdatedAt = now;

        var pending = await _db.ReminderOutbox
            .Where(r => r.AppointmentId == liveBooking.Id && r.ProcessedAt == null)
            .ToListAsync(ct);
        foreach (var reminder in pending)
        {
            reminder.ProcessedAt = now; // never remind about a visit that is not happening
        }

        _logger.LogInformation("Released booking {Number}", number);
        return new ReleasedBooking(liveBooking.Id, number, liveBooking.GoogleEventId);
    }

    private IReadOnlyList<ConversationEvent> AddEvents(Guid conversationId, TransitionResult result, DateTime now)
    {
        var added = new List<ConversationEvent>();
        foreach (var evt in result.Events)
        {
            var entity = new ConversationEvent
            {
                Id = UuidV7.NewGuid(), ConversationId = conversationId, Type = evt.Type,
                FromState = evt.FromState, ToState = evt.ToState, Detail = Detail(evt.Detail), CreatedAt = now,
            };
            _db.ConversationEvents.Add(entity);
            added.Add(entity);
        }

        return added;
    }

    /// <summary>
    /// Takes back everything this turn wrote after a refused commit. SaveChanges is
    /// transactional so nothing reached the database, but the change tracker still holds
    /// it all: the new rows are detached and the released appointment is RELOADED, which
    /// is what puts its committed values back and keeps it live.
    /// </summary>
    private async Task WithdrawAsync(
        DraftBooking draft, ReleasedBooking? released, IReadOnlyList<ConversationEvent> events, CancellationToken ct)
    {
        _db.Entry(draft.Appointment).State = EntityState.Detached;
        _db.Entry(draft.Reminder).State = EntityState.Detached;
        _db.Entry(draft.Event).State = EntityState.Detached;

        foreach (var evt in events)
        {
            _db.Entry(evt).State = EntityState.Detached;
        }

        if (released is null)
        {
            return;
        }

        var appointment = _db.ChangeTracker.Entries<Appointment>()
            .FirstOrDefault(e => e.Entity.Id == released.AppointmentId);
        if (appointment is not null)
        {
            await appointment.ReloadAsync(ct);
        }

        foreach (var reminder in _db.ChangeTracker.Entries<ReminderOutbox>()
                     .Where(e => e.Entity.AppointmentId == released.AppointmentId).ToList())
        {
            await reminder.ReloadAsync(ct);
        }
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // A re-delivered inbound (wa_message_id) or a slot booked at the same instant
            // (ux_appointments_clinic_start_booked) — the unique index does its job; we
            // drop this turn rather than double-store or double-book.
            _logger.LogInformation(ex, "Save hit a unique constraint; turn dropped (duplicate inbound or slot race)");
        }
    }

    /// <summary>
    /// Persists the appointment and its reminder (DATA_MODEL 2.7/2.8). The
    /// (clinic_id, starts_at) unique index on booked rows is the real guard against a
    /// double booking (CONSTITUTION art. 5; the machine also pre-checks). Returns the
    /// assigned booking_number for the confirmation message.
    /// </summary>
    /// <summary>
    /// Tells the clinic, on its own WhatsApp number, that a booking was made. The patient
    /// gets a confirmation; without this nobody tells the clinic, and the owner has to
    /// keep the dashboard open to find out. Never allowed to affect the patient's turn: a
    /// failure here is logged and nothing more.
    /// </summary>
    private async Task NotifyClinicOfBookingAsync(
        Clinic clinic, Patient patient, IReadOnlyList<Service> services, Appointment appointment, CancellationToken ct)
    {
        var service = services.FirstOrDefault(s => s.Id == appointment.ServiceId);
        // The clinic's own copy is always Arabic; the patient's language is the patient's.
        var (labelAr, _) = _slots.Label(appointment.StartsAt, clinic);

        var body = BotMessages.Get("clinic_new_booking", "ar")
            .Replace("{booking_number}", appointment.BookingNumber)
            .Replace("{name}", service is null ? string.Empty : service.NameAr)
            .Replace("{slot_label}", labelAr)
            .Replace("{patient}", PatientLabel(patient));

        await NotifyClinicAsync(body, "booking " + appointment.BookingNumber, ct);
    }

    /// <summary>
    /// Tells the clinic that a conversation is waiting for a human. The handoff message
    /// promises the patient that someone will reply; until this existed, nothing actually
    /// reached a person, so the promise depended on somebody watching the dashboard.
    /// </summary>
    private async Task NotifyClinicOfHandoffAsync(
        Patient patient, HandoffReason reason, string? lastMessage, CancellationToken ct)
    {
        var body = BotMessages.Get("clinic_handoff", "ar")
            .Replace("{reason}", reason.ToString())
            .Replace("{patient}", PatientLabel(patient))
            .Replace("{last_message}", Trim(lastMessage, 160));

        await NotifyClinicAsync(body, "handoff (" + reason + ")", ct);
    }

    private async Task NotifyClinicAsync(string body, string what, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_notifyClinicNumber))
        {
            return; // not configured: the dashboard stays the only channel
        }

        try
        {
            // The clinic is addressed by its phone number, so both arguments carry it.
            var send = await _sender.SendAsync(_notifyClinicNumber, _notifyClinicNumber, new TextMessage(body), ct);
            if (!send.Success)
            {
                _logger.LogWarning("Could not tell the clinic about {What}: error {Code}", what, send.ErrorCode);
            }
        }
        catch (Exception ex)
        {
            // The patient's booking must never fail because the clinic's copy did.
            _logger.LogWarning(ex, "Telling the clinic about {What} threw", what);
        }
    }

    private static string PatientLabel(Patient patient)
        => PatientNameRules.LooksLikeReal(patient.ProfileName) ? patient.ProfileName! : patient.WaId ?? patient.UserId;

    private static string Trim(string? text, int max)
    {
        var t = text?.Replace('\n', ' ').Trim();
        return string.IsNullOrEmpty(t) ? "-" : t.Length <= max ? t : t[..max] + "…";
    }

    /// <summary>An appointment written to the change tracker but not yet committed, with
    /// the rows that must be withdrawn with it if the unique index refuses the slot.</summary>
    private sealed record DraftBooking(Appointment Appointment, ReminderOutbox Reminder, ConversationEvent Event);

    /// <summary>True for the (clinic_id, starts_at) unique index on booked rows — the
    /// double-booking guard — and not for any other unique violation.</summary>
    private static bool IsSlotRaceViolation(DbUpdateException ex)
        => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
            && pg.ConstraintName is { } name
            && name.Contains("clinic_start_booked", StringComparison.Ordinal);

    private async Task<DraftBooking> CreateBookingAsync(
        Conversation conversation, Patient patient, Clinic clinic, BookingRequest request, DateTime now, CancellationToken ct)
    {
        // The number comes from a database sequence, not from counting the rows. Counting
        // is a read-then-write: two patients booking different times at the same instant
        // both compute the same number, the unique index refuses the loser, and that turn
        // ends in silence. A sequence cannot hand out the same value twice, so the
        // collision is impossible rather than unlikely (the same move as the commit
        // point). It starts at 1003 because the seeder writes SL-1001 and SL-1002.
        var next = await _db.Database
            .SqlQueryRaw<long>($"SELECT nextval('{AppDbContext.BookingNumberSequence}') AS \"Value\"")
            .SingleAsync(ct);
        var bookingNumber = $"SL-{next}";

        var appointment = new Appointment
        {
            Id = UuidV7.NewGuid(), ClinicId = clinic.Id, PatientId = patient.Id,
            ConversationId = conversation.Id, ServiceId = request.ServiceId, BookingNumber = bookingNumber,
            StartsAt = request.StartUtc, EndsAt = request.EndUtc, Status = AppointmentStatus.Booked,
            PriceAmount = request.PriceAmount, Currency = request.Currency,
            CalendarSync = CalendarSync.Pending, CreatedAt = now, UpdatedAt = now,
        };
        _db.Appointments.Add(appointment);

        var reminder = new ReminderOutbox
        {
            Id = UuidV7.NewGuid(), AppointmentId = appointment.Id,
            DueAt = request.StartUtc.AddMinutes(-clinic.ReminderOffsetMinutes), CreatedAt = now,
        };
        _db.ReminderOutbox.Add(reminder);

        var bookingEvent = new ConversationEvent
        {
            Id = UuidV7.NewGuid(), ConversationId = conversation.Id, Type = ConversationEventType.Booking,
            Detail = JsonSerializer.Serialize(new { bookingNumber }), CreatedAt = now,
        };
        _db.ConversationEvents.Add(bookingEvent);

        return new DraftBooking(appointment, reminder, bookingEvent);
    }

    private static OutboundMessage WithBookingNumber(OutboundMessage message, string bookingNumber) => message switch
    {
        TextMessage t => t with { Body = t.Body.Replace("{booking_number}", bookingNumber) },
        _ => message,
    };

    private static OutboundMessage WithBody(OutboundMessage message, string body) => message switch
    {
        TextMessage t => t with { Body = body },
        ButtonMessage b => b with { Body = body },
        ListMessage l => l with { Body = body },
        _ => message,
    };

    private static (MessageType Type, string Body) Render(OutboundMessage message) => message switch
    {
        TextMessage t => (MessageType.Text, t.Body),
        ButtonMessage b => (MessageType.Interactive, b.Body),
        ListMessage l => (MessageType.Interactive, l.Body),
        _ => (MessageType.Text, string.Empty),
    };

    private static string? Detail(string? detail)
        => detail is null ? null : JsonSerializer.Serialize(new { detail });

    private static readonly string[] DayNames = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };

    private static string HoursSummary(IReadOnlyList<WorkingHour> hours)
        => string.Join(", ", hours
            .OrderBy(h => h.DayOfWeek)
            .Select(h => h.IsClosed || h.OpensAt is null || h.ClosesAt is null
                ? $"{DayNames[h.DayOfWeek]} closed"
                : $"{DayNames[h.DayOfWeek]} {h.OpensAt.Value:HH\\:mm}-{h.ClosesAt.Value:HH\\:mm}"));

    private static DateOnly ClinicToday(Clinic clinic)
    {
        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(clinic.Timezone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            tz = TimeZoneInfo.CreateCustomTimeZone("clinic", TimeSpan.FromHours(4), "Clinic", "Clinic");
        }

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz).DateTime);
    }

    private static IReadOnlyList<OfferedSlot>? ParseOfferedSlots(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<List<OfferedSlot>>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
