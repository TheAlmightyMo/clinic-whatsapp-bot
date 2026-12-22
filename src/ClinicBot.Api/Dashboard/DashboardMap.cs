using System.Text;
using System.Text.Json.Nodes;

namespace ClinicBot.Api.Dashboard;

/// <summary>Small mappers shared by the dashboard controllers.</summary>
public static class DashboardMap
{
    /// <summary>Enum name to the snake_case the API uses (StateTransition -> state_transition, Bot -> bot).</summary>
    public static string Snake(Enum value)
    {
        var name = value.ToString();
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0)
                {
                    sb.Append('_');
                }

                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>Parses a stored conversation_events detail (JSON text) back into JSON for the timeline.</summary>
    public static JsonNode? Json(string? detail)
    {
        if (string.IsNullOrEmpty(detail))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(detail);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
