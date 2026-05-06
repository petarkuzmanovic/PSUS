using System.Globalization;

namespace PSUS.Jobs;

// Pomocna klasa koja parsira payload string u kljuc-vrednost recnik.
// Format payloada: "kljuc:vrednost,kljuc:vrednost"
// Primer: "numbers:10_000,threads:3" ili "delay:1_500"
// Donja crta u brojevima se uklanja pre parsiranja (10_000 -> 10000).
internal static class PayloadParser
{
    public static Dictionary<string, string> Parse(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            throw new ArgumentException("Payload ne sme biti prazan.", nameof(payload));

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var segment in payload.Split(',', StringSplitOptions.RemoveEmptyEntries
                                                  | StringSplitOptions.TrimEntries))
        {
            // Svaki segment treba da ima tacno jedan dvotacku: "kljuc:vrednost"
            var parts = segment.Split(':', 2);
            if (parts.Length != 2)
                throw new FormatException($"Neispravan segment u payloadu: '{segment}'.");

            result[parts[0].Trim()] = parts[1].Trim();
        }

        return result;
    }

    // Parsira broj i uklanja '_' separatore (npr. "10_000" -> 10000).
    public static int ParseInt(string raw)
    {
        var clean = raw.Replace("_", "").Replace(" ", "");
        return int.Parse(clean, CultureInfo.InvariantCulture);
    }
}
