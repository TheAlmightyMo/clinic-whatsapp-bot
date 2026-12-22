using System.Globalization;
using System.Text;
using ClinicBot.Domain.Entities;

namespace ClinicBot.Domain.Booking;

/// <summary>A time already taken by a booked appointment (UTC).</summary>
public sealed record BookedSlot(DateTime StartUtc, DateTime EndUtc);

/// <summary>An available appointment slot with its display labels.</summary>
public sealed record SlotOption(
    DateTime StartUtc,
    DateTime EndUtc,
    string LabelAr,
    string LabelEn,
    string ShortAr,
    string ShortEn);

/// <summary>
/// Computes the next available slots for a service (CONVERSATION_SPEC.md section 11,
/// DATA_MODEL.md section 6): walk the working hours in clinic time from
/// now + min_lead over the booking horizon, step by slot_minutes, drop anything
/// that overlaps a booked appointment, return the window. Pure — the clock is a
/// parameter, so it is deterministic in tests.
/// </summary>
public sealed class SlotService
{
    public IReadOnlyList<SlotOption> NextSlots(
        int durationMinutes,
        IReadOnlyList<WorkingHour> workingHours,
        IReadOnlyList<BookedSlot> bookedSlots,
        Clinic clinic,
        DateTimeOffset nowUtc,
        int count = 3,
        int skip = 0)
    {
        if (clinic.SlotMinutes <= 0 || durationMinutes <= 0)
        {
            return Array.Empty<SlotOption>(); // misconfigured — avoid an infinite step
        }

        var tz = ResolveTimeZone(clinic.Timezone);
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime;
        var earliestLocal = nowLocal.AddMinutes(clinic.MinLeadMinutes);
        var duration = TimeSpan.FromMinutes(durationMinutes);
        var byDay = new Dictionary<short, WorkingHour>();
        foreach (var wh in workingHours)
        {
            byDay[wh.DayOfWeek] = wh;
        }

        var found = new List<SlotOption>();
        var startDate = nowLocal.Date;

        for (var dayOffset = 0; dayOffset <= clinic.BookingHorizonDays && found.Count < skip + count; dayOffset++)
        {
            var date = startDate.AddDays(dayOffset);
            var dow = (short)(int)date.DayOfWeek;
            if (!byDay.TryGetValue(dow, out var hours) || hours.IsClosed
                || hours.OpensAt is null || hours.ClosesAt is null)
            {
                continue;
            }

            var opens = date + hours.OpensAt.Value.ToTimeSpan();
            var closes = date + hours.ClosesAt.Value.ToTimeSpan();

            for (var slotLocal = opens; slotLocal + duration <= closes; slotLocal = slotLocal.AddMinutes(clinic.SlotMinutes))
            {
                if (slotLocal < earliestLocal)
                {
                    continue;
                }

                var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(slotLocal, DateTimeKind.Unspecified), tz);
                var endUtc = startUtc.Add(duration);
                if (bookedSlots.Any(b => startUtc < b.EndUtc && endUtc > b.StartUtc))
                {
                    continue; // overlaps a booking (interval overlap)
                }

                found.Add(new SlotOption(startUtc, endUtc,
                    LabelAr(slotLocal), LabelEn(slotLocal), ShortAr(slotLocal), ShortEn(slotLocal)));
                if (found.Count >= skip + count)
                {
                    break;
                }
            }
        }

        return found.Skip(skip).Take(count).ToList();
    }

    /// <summary>The clinic-local wall clock for a UTC instant — used to walk the days of
    /// the booking horizon when the patient names a time without a date.</summary>
    public DateTime LocalNow(Clinic clinic, DateTimeOffset nowUtc)
        => TimeZoneInfo.ConvertTime(nowUtc, ResolveTimeZone(clinic.Timezone)).DateTime;

    /// <summary>A stored UTC slot start as clinic-local time, so a requested "12:00" can
    /// be compared against the slots that were actually offered.</summary>
    public DateTime ToClinicLocal(DateTime startUtc, Clinic clinic)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), ResolveTimeZone(clinic.Timezone));

    /// <summary>
    /// Validates a specific requested clinic-local start time against real
    /// availability (the LLM proposes a time; this is the authority that confirms or
    /// rejects it — the model never decides a slot). Returns the matching
    /// <see cref="SlotOption"/> when the time is within the lead window and the booking
    /// horizon, falls on an open working-hours slot boundary, fits the duration, and
    /// overlaps no booking; otherwise null, and the caller offers the nearest slots.
    /// </summary>
    public SlotOption? FindAvailableSlotAt(
        DateTime requestedLocal,
        int durationMinutes,
        IReadOnlyList<WorkingHour> workingHours,
        IReadOnlyList<BookedSlot> bookedSlots,
        Clinic clinic,
        DateTimeOffset nowUtc)
    {
        if (clinic.SlotMinutes <= 0 || durationMinutes <= 0)
        {
            return null;
        }

        var tz = ResolveTimeZone(clinic.Timezone);
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime;
        var earliestLocal = nowLocal.AddMinutes(clinic.MinLeadMinutes);
        if (requestedLocal < earliestLocal)
        {
            return null; // too soon (or in the past)
        }

        var daysAhead = (requestedLocal.Date - nowLocal.Date).TotalDays;
        if (daysAhead < 0 || daysAhead > clinic.BookingHorizonDays)
        {
            return null; // outside the booking horizon
        }

        var dow = (short)(int)requestedLocal.DayOfWeek;
        var hours = workingHours.FirstOrDefault(w => w.DayOfWeek == dow);
        if (hours is null || hours.IsClosed || hours.OpensAt is null || hours.ClosesAt is null)
        {
            return null; // clinic closed that day
        }

        var opens = requestedLocal.Date + hours.OpensAt.Value.ToTimeSpan();
        var closes = requestedLocal.Date + hours.ClosesAt.Value.ToTimeSpan();
        var duration = TimeSpan.FromMinutes(durationMinutes);
        if (requestedLocal < opens || requestedLocal + duration > closes)
        {
            return null; // outside opening hours
        }

        // Must land on a slot boundary (e.g. :00 / :30 for a 30-minute grid).
        var minutesFromOpen = (requestedLocal - opens).TotalMinutes;
        if (minutesFromOpen % clinic.SlotMinutes != 0)
        {
            return null;
        }

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(requestedLocal, DateTimeKind.Unspecified), tz);
        var endUtc = startUtc.Add(duration);
        if (bookedSlots.Any(b => startUtc < b.EndUtc && endUtc > b.StartUtc))
        {
            return null; // the requested time is taken
        }

        return new SlotOption(startUtc, endUtc,
            LabelAr(requestedLocal), LabelEn(requestedLocal), ShortAr(requestedLocal), ShortEn(requestedLocal));
    }

    /// <summary>
    /// Formats a stored UTC appointment time as the patient-facing label (ar/en) in
    /// clinic time — same wording as an offered slot, so "my appointment" reads the
    /// same as the confirmation did (T20).
    /// </summary>
    public (string Ar, string En) Label(DateTime startUtc, Clinic clinic)
    {
        var tz = ResolveTimeZone(clinic.Timezone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), tz);
        return (LabelAr(local), LabelEn(local));
    }

    private static TimeZoneInfo ResolveTimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Asia/Dubai is UTC+4 with no DST.
            return TimeZoneInfo.CreateCustomTimeZone("clinic", TimeSpan.FromHours(4), "Clinic", "Clinic");
        }
    }

    private static readonly string[] DaysAr =
        { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };

    private static readonly string[] DaysEn = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };

    private static readonly string[] MonthsAr =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر",
    };

    private static string LabelAr(DateTime t)
        => $"{DaysAr[(int)t.DayOfWeek]} {Ar(t.Day)} {MonthsAr[t.Month - 1]}، {Ar(Hour12(t))}:{Ar2(t.Minute)} {(t.Hour < 12 ? "صباحاً" : "مساءً")}";

    private static string LabelEn(DateTime t)
        => $"{DaysEn[(int)t.DayOfWeek]} {t.Day} {t.ToString("MMMM", CultureInfo.InvariantCulture)}, {Hour12(t)}:{t.Minute:D2} {(t.Hour < 12 ? "AM" : "PM")}";

    private static string ShortAr(DateTime t) => $"{DaysAr[(int)t.DayOfWeek]} {Ar2(t.Hour)}:{Ar2(t.Minute)}";

    private static string ShortEn(DateTime t) => $"{DaysEn[(int)t.DayOfWeek]} {t.Hour:D2}:{t.Minute:D2}";

    private static int Hour12(DateTime t) => ((t.Hour + 11) % 12) + 1;

    private static string Ar(int value)
    {
        var sb = new StringBuilder();
        foreach (var c in value.ToString(CultureInfo.InvariantCulture))
        {
            sb.Append(c is >= '0' and <= '9' ? (char)('\u0660' + (c - '0')) : c);
        }

        return sb.ToString();
    }

    // Two Arabic-Indic digits (leading zero when needed), for minutes/24h hours.
    private static string Ar2(int value) => value < 10 ? "\u0660" + Ar(value) : Ar(value);
}
