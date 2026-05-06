namespace PSUS.Jobs;

// Broji proste brojeve u opsegu [2, N] paralelno na vise niti.
// Broj niti se klampuje na [1, 8] kako zahteva specifikacija.
public static class PrimeJob
{
    public static int Execute(string payload, CancellationToken ct)
    {
        var (n, threadCount) = ParsePayload(payload);
        if (n < 2) return 0;

        // Delimo opseg [2..N] na threadCount priblizno jednakih delova.
        // Svaki deo se broji u posebnom Task-u (background nit).
        int total = n - 1;
        int chunkSize = (total + threadCount - 1) / threadCount;

        var tasks = new Task<int>[threadCount];
        for (int i = 0; i < threadCount; i++)
        {
            int from = 2 + i * chunkSize;
            int to   = Math.Min(from + chunkSize - 1, n);
            int capturedFrom = from;
            int capturedTo   = to;

            tasks[i] = Task.Run(() => CountInRange(capturedFrom, capturedTo, ct), ct);
        }

        // Cekamo da svi Task-ovi zavrse. Ako doe do otkazivanja (timeout),
        // baca se OperationCanceledException.
        Task.WaitAll(tasks, ct);
        ct.ThrowIfCancellationRequested();

        // Sabiramo rezultate svih Task-ova.
        return tasks.Sum(t => t.Result);
    }

    // Parsira payload i vraca (N, broj_niti).
    // Klampuje broj niti na [1, 8].
    public static (int n, int threads) ParsePayload(string payload)
    {
        var dict = PayloadParser.Parse(payload);

        if (!dict.TryGetValue("numbers", out var nStr))
            throw new FormatException("Prime payload mora sadrzati 'numbers'.");
        if (!dict.TryGetValue("threads", out var tStr))
            throw new FormatException("Prime payload mora sadrzati 'threads'.");

        int n = PayloadParser.ParseInt(nStr);
        int t = Math.Clamp(PayloadParser.ParseInt(tStr), 1, 8); // specifikacija: [1,8]
        return (n, t);
    }

    // Broji proste u opsegu [from, to]. Proverava otkazivanje svakih 1024 koraka.
    private static int CountInRange(int from, int to, CancellationToken ct)
    {
        if (from > to) return 0;
        int count = 0;
        for (int k = from; k <= to; k++)
        {
            // Provera otkazivanja — ne proveravamo svaki korak jer je skupo.
            if ((k & 1023) == 0)
                ct.ThrowIfCancellationRequested();
            if (IsPrime(k)) count++;
        }
        return count;
    }

    private static bool IsPrime(int n)
    {
        if (n < 2) return false;
        if (n < 4) return true;
        if ((n & 1) == 0) return false;    // paran broj
        if (n % 3 == 0) return false;
        // 6k±1 trial division — preskacemo parne i deljive sa 3
        for (int i = 5; (long)i * i <= n; i += 6)
        {
            if (n % i == 0 || n % (i + 2) == 0) return false;
        }
        return true;
    }
}
