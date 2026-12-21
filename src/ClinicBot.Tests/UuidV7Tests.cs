using ClinicBot.Domain.Common;
using Xunit;

namespace ClinicBot.Tests;

public class UuidV7Tests
{
    [Fact]
    public void Has_version_7_and_rfc_variant()
    {
        var bytes = UuidV7.NewGuid().ToByteArray(bigEndian: true);
        Assert.Equal(0x70, bytes[6] & 0xF0); // version 7 in the high nibble of byte 6
        Assert.Equal(0x80, bytes[8] & 0xC0); // variant 10xx in the high bits of byte 8
    }

    [Fact]
    public void Later_timestamp_sorts_after_earlier()
    {
        var earlier = UuidV7.NewGuid(DateTimeOffset.FromUnixTimeMilliseconds(1_000_000_000_000))
            .ToByteArray(bigEndian: true);
        var later = UuidV7.NewGuid(DateTimeOffset.FromUnixTimeMilliseconds(2_000_000_000_000))
            .ToByteArray(bigEndian: true);
        Assert.True(Compare(earlier, later) < 0);
    }

    [Fact]
    public void Generates_distinct_values()
    {
        var seen = new HashSet<Guid>();
        for (var i = 0; i < 1000; i++)
        {
            Assert.True(seen.Add(UuidV7.NewGuid()));
        }
    }

    private static int Compare(byte[] a, byte[] b)
    {
        for (var i = 0; i < a.Length; i++)
        {
            var c = a[i].CompareTo(b[i]);
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }
}
