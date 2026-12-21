using ClinicBot.Domain.Booking;
using ClinicBot.Domain.Entities;
using Xunit;

namespace ClinicBot.Tests;

public class SlotServiceTests
{
    // Dec 2026: 21 = Monday, 24 = Thursday, 25 = Friday (closed), 26 = Saturday.
    private static readonly SlotService Slots = new();

    private static Clinic Clinic(int minLead = 120, int horizon = 7, int slotMinutes = 30) => new()
    {
        Slug = "x", NameAr = "x", NameEn = "x", Timezone = "Asia/Dubai", Currency = "AED",
        PhoneDisplay = "x", AddressAr = "x", AddressEn = "x",
        SlotMinutes = slotMinutes, MinLeadMinutes = minLead, BookingHorizonDays = horizon,
    };

    private static List<WorkingHour> Hours()
    {
        static WorkingHour Open(short d) => new() { DayOfWeek = d, IsClosed = false, OpensAt = new TimeOnly(9, 0), ClosesAt = new TimeOnly(18, 0) };
        static WorkingHour Closed(short d) => new() { DayOfWeek = d, IsClosed = true };
        return new List<WorkingHour> { Open(6), Open(0), Open(1), Open(2), Open(3), Open(4), Closed(5) };
    }

    private static DateTimeOffset Utc(int day, int hour, int minute = 0)
        => new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void Skips_slots_before_now_plus_min_lead()
    {
        // Mon 10:00 Dubai (06:00 UTC); min_lead 120 -> first slot 12:00 Dubai (08:00 UTC).
        var slots = Slots.NextSlots(30, Hours(), Array.Empty<BookedSlot>(), Clinic(), Utc(21, 6));
        Assert.Equal(3, slots.Count);
        Assert.Equal(new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc), slots[0].StartUtc);
        Assert.StartsWith("Mon 12:00", slots[0].ShortEn);
        Assert.Contains("الاثنين", slots[0].LabelAr);
        Assert.Contains("ديسمبر", slots[0].LabelAr);
    }

    [Fact]
    public void Friday_is_closed_and_skipped()
    {
        // Thu 17:50 Dubai: Thursday is exhausted (lead pushes past closing), Friday closed -> Saturday.
        var slots = Slots.NextSlots(30, Hours(), Array.Empty<BookedSlot>(), Clinic(), Utc(24, 13, 50));
        Assert.StartsWith("Sat", slots[0].ShortEn);
        Assert.All(slots, s => Assert.DoesNotContain("Fri", s.ShortEn));
    }

    [Fact]
    public void Last_slot_of_the_day_is_before_closing()
    {
        // Mon 09:00 Dubai, no lead: the last 30-min slot is 17:30 (17:30-18:00), never 18:00.
        var slots = Slots.NextSlots(30, Hours(), Array.Empty<BookedSlot>(), Clinic(minLead: 0), Utc(21, 5), count: 100);
        var monday = slots.Where(s => s.ShortEn.StartsWith("Mon")).ToList();
        Assert.Equal("Mon 17:30", monday[^1].ShortEn);
        Assert.DoesNotContain(slots, s => s.ShortEn == "Mon 18:00");
    }

    [Fact]
    public void Overlapping_a_booking_is_excluded()
    {
        // Book 10:00-10:30 Dubai (06:00-06:30 UTC): 10:00 is gone, 09:30 and 10:30 remain.
        var booked = new[]
        {
            new BookedSlot(new DateTime(2026, 12, 21, 6, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 21, 6, 30, 0, DateTimeKind.Utc)),
        };
        var slots = Slots.NextSlots(30, Hours(), booked, Clinic(minLead: 0), Utc(21, 5), count: 10);
        Assert.DoesNotContain(slots, s => s.ShortEn == "Mon 10:00");
        Assert.Contains(slots, s => s.ShortEn == "Mon 09:30");
        Assert.Contains(slots, s => s.ShortEn == "Mon 10:30");
    }

    [Fact]
    public void No_availability_returns_empty()
    {
        // Friday with a zero-day horizon: nothing open in range.
        var slots = Slots.NextSlots(30, Hours(), Array.Empty<BookedSlot>(), Clinic(horizon: 0), Utc(25, 10));
        Assert.Empty(slots);
    }

    [Fact]
    public void Skip_pages_to_later_slots()
    {
        var first = Slots.NextSlots(30, Hours(), Array.Empty<BookedSlot>(), Clinic(minLead: 0), Utc(21, 5), count: 3);
        var next = Slots.NextSlots(30, Hours(), Array.Empty<BookedSlot>(), Clinic(minLead: 0), Utc(21, 5), count: 3, skip: 3);
        Assert.NotEqual(first[0].StartUtc, next[0].StartUtc);
        Assert.Equal(first[^1].EndUtc, next[0].StartUtc); // contiguous: 4th slot starts where the 3rd ends
    }
}
