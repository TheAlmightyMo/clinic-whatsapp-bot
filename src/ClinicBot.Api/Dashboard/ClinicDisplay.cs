using System.Globalization;
using System.Text;
using ClinicBot.Domain.Entities;

namespace ClinicBot.Api.Dashboard;

/// <summary>
/// Formats UTC instants in the clinic's time zone for the dashboard's <c>display…</c>
/// fields (API_CONTRACT.md section 1), and masks phone numbers. Arabic, with
/// Arabic-Indic digits.
/// </summary>
public static class ClinicDisplay
{
    private static readonly string[] MonthsAr =
        { "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر" };

    private static readonly string[] DaysAr =
        { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };

    public static DateTime ToLocal(DateTime utc, Clinic clinic)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ResolveTimeZone(clinic.Timezone));

    /// <summary>Midnight today in the clinic's time zone, as a UTC instant (for default date windows).</summary>
    public static DateTime StartOfTodayUtc(Clinic clinic)
    {
        var tz = ResolveTimeZone(clinic.Timezone);
        var localMidnight = DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).Date, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localMidnight, tz);
    }

    /// <summary>e.g. "٢٠ ديسمبر ٢٠٢٦، ٩:٠٥ م" — for updatedAt/sentAt.</summary>
    public static string DateTimeAr(DateTime utc, Clinic clinic)
    {
        var t = ToLocal(utc, clinic);
        return $"{Ar(t.Day)} {MonthsAr[t.Month - 1]} {Ar(t.Year)}، {Ar(Hour12(t))}:{Ar2(t.Minute)} {Meridiem(t, false)}";
    }

    /// <summary>e.g. "السبت ٢١ ديسمبر، ١٠:٠٠ صباحاً" — for an appointment's displayStart.</summary>
    public static string StartLabelAr(DateTime utc, Clinic clinic)
    {
        var t = ToLocal(utc, clinic);
        return $"{DaysAr[(int)t.DayOfWeek]} {Ar(t.Day)} {MonthsAr[t.Month - 1]}، {Ar(Hour12(t))}:{Ar2(t.Minute)} {Meridiem(t, true)}";
    }

    /// <summary>"+9715••••6789" — keep the country prefix and last four, mask the middle.</summary>
    public static string? MaskPhone(string? waId)
    {
        if (string.IsNullOrWhiteSpace(waId))
        {
            return null;
        }

        return waId.Length < 8 ? "+" + waId : $"+{waId[..4]}••••{waId[^4..]}";
    }

    private static string Meridiem(DateTime t, bool full)
        => t.Hour < 12 ? (full ? "صباحاً" : "ص") : (full ? "مساءً" : "م");

    private static int Hour12(DateTime t) => ((t.Hour + 11) % 12) + 1;

    private static TimeZoneInfo ResolveTimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("clinic", TimeSpan.FromHours(4), "Clinic", "Clinic");
        }
    }

    private static string Ar(int value)
    {
        var sb = new StringBuilder();
        foreach (var c in value.ToString(CultureInfo.InvariantCulture))
        {
            sb.Append(c is >= '0' and <= '9' ? (char)('\u0660' + (c - '0')) : c);
        }

        return sb.ToString();
    }

    private static string Ar2(int value) => value < 10 ? "\u0660" + Ar(value) : Ar(value);
}
