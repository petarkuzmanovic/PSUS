namespace PSUS.Jobs;

// Simulira citanje stanja sa adrese: blokira nit za 'delay' ms,
// zatim vraca nasumican broj iz [0, 100].
public static class IOJob
{
    public static int Execute(string payload, CancellationToken ct)
    {
        int delayMs = ParsePayload(payload);

        if (delayMs > 0)
        {
            // Koristimo WaitHandle.WaitOne umesto Thread.Sleep jer je
            // moguce otkazati cekanje kada istekne 2s timeout.
            // Thread.Sleep se ne moze prekinuti — posao bi bio zaglavio.
            // WaitOne vraca true ako je token otkazan pre isteka vremena.
            bool cancelled = ct.WaitHandle.WaitOne(delayMs);
            if (cancelled) ct.ThrowIfCancellationRequested();
        }

        // Nasumican broj u [0, 100] — Random.Shared je thread-safe u .NET 6+
        return Random.Shared.Next(0, 101);
    }

    public static int ParsePayload(string payload)
    {
        var dict = PayloadParser.Parse(payload);

        if (!dict.TryGetValue("delay", out var raw))
            throw new FormatException("IO payload mora sadrzati 'delay'.");

        int delay = PayloadParser.ParseInt(raw);
        if (delay < 0)
            throw new FormatException("Delay mora biti pozitivan broj.");

        return delay;
    }
}
