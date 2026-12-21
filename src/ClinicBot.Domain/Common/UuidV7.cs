using System.Security.Cryptography;

namespace ClinicBot.Domain.Common;

/// <summary>
/// Generates UUID version 7 values (RFC 9562): a 48-bit Unix-millisecond
/// timestamp in the high bytes followed by random bits, so primary keys are
/// globally unique yet ordered by creation time (good for the time-based
/// indexes and timelines in this project).
///
/// Written by hand on purpose: DATA_MODEL.md asks for Guid.CreateVersion7(), but
/// that API is .NET 9+ and this project targets .NET 8. A single method is not
/// worth taking a NuGet dependency or bumping the target framework.
/// </summary>
public static class UuidV7
{
    /// <summary>A new UUIDv7 stamped with the current UTC time.</summary>
    public static Guid NewGuid() => NewGuid(DateTimeOffset.UtcNow);

    /// <summary>A new UUIDv7 stamped with the given time (used by tests).</summary>
    public static Guid NewGuid(DateTimeOffset timestamp)
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);

        long unixMs = timestamp.ToUnixTimeMilliseconds();
        bytes[0] = (byte)(unixMs >> 40);
        bytes[1] = (byte)(unixMs >> 32);
        bytes[2] = (byte)(unixMs >> 24);
        bytes[3] = (byte)(unixMs >> 16);
        bytes[4] = (byte)(unixMs >> 8);
        bytes[5] = (byte)unixMs;

        // Version 7 in the high nibble of byte 6.
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x70);
        // Variant 0b10 in the two high bits of byte 8.
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        // Treat the 16 bytes as big-endian so the textual (and PostgreSQL uuid)
        // form matches the RFC byte layout and therefore sorts by time.
        return new Guid(bytes, bigEndian: true);
    }
}
