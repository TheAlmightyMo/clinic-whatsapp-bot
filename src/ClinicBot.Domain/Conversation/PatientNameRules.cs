namespace ClinicBot.Domain.Conversation;

/// <summary>
/// Whether a WhatsApp profile name looks like a real name we can greet with
/// (instinct #4): letters, a sane length, no digits, no emoji or symbols. A handle
/// like "Mahmood_Mido25" fails, so the bot stays neutral instead of greeting a
/// username. When this returns false the flow should ask for the name.
/// </summary>
public static class PatientNameRules
{
    public static bool LooksLikeReal(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var n = name.Trim();
        if (n.Length < 2 || n.Length > 40)
        {
            return false;
        }

        var hasLetter = false;
        foreach (var ch in n)
        {
            if (char.IsDigit(ch))
            {
                return false; // real names don't carry digits
            }

            if (char.IsLetter(ch))
            {
                hasLetter = true;
            }
            else if (!(char.IsWhiteSpace(ch) || ch is '-' or '\'' or '.'))
            {
                return false; // underscore, emoji, other symbols -> not a name
            }
        }

        return hasLetter;
    }
}
