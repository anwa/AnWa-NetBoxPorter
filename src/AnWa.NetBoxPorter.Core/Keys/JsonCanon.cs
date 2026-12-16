using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AnWa.NetBoxPorter.Core.Keys;

/// <summary>
/// A canonical text of a JSON value: object members sorted by name, numbers in one form (<c>1.0</c> equals <c>1</c>).
/// Two values with the same canonical text are equal, regardless of whether they came from NetBox, JSON or YAML.
/// </summary>
public static class JsonCanon
{
    public static string Of(JsonNode? node)
    {
        var text = new StringBuilder();
        Write(node, text);
        return text.ToString();
    }

    public static bool Equal(JsonNode? a, JsonNode? b) => Of(a) == Of(b);

    private static void Write(JsonNode? node, StringBuilder text)
    {
        switch (node)
        {
            case null:
                text.Append("null");
                break;

            case JsonObject map:
                text.Append('{');
                bool first = true;
                foreach ((string name, JsonNode? value) in map.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        text.Append(',');
                    }

                    first = false;
                    text.Append(JsonSerializer.Serialize(name)).Append(':');
                    Write(value, text);
                }

                text.Append('}');
                break;

            case JsonArray array:
                text.Append('[');
                for (int i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        text.Append(',');
                    }

                    Write(array[i], text);
                }

                text.Append(']');
                break;

            case JsonValue value:
                switch (value.GetValueKind())
                {
                    case JsonValueKind.String:
                        text.Append(JsonSerializer.Serialize(value.GetValue<string>()));
                        break;
                    case JsonValueKind.Number:
                        text.Append(Number(value.ToJsonString()));
                        break;
                    case JsonValueKind.True:
                        text.Append("true");
                        break;
                    case JsonValueKind.False:
                        text.Append("false");
                        break;
                    default:
                        text.Append("null");
                        break;
                }

                break;
        }
    }

    private static string Number(string raw)
    {
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number))
        {
            // Dividing by 1.000… removes trailing zeros of the scale: 1.50 -> 1.5, 1.0 -> 1.
            return (number / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
        }

        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value.ToString("R", CultureInfo.InvariantCulture)
            : raw;
    }
}
