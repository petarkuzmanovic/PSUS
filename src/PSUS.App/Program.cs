using PSUS;

namespace PSUS.App;

public static class Program
{
    public static async Task Main(string[] args)
    {
        Console.WriteLine("=== Sistem za obradu industrijskih zadataka ===");

        // 1. Ucitaj konfiguraciju iz XML fajla
        SystemConfig config;
        try
        {
            string cfgPath = args.Length > 0 ? args[0] : "SystemConfig.xml";
            config = SystemConfig.Load(cfgPath);
            Console.WriteLine($"Konfiguracija ucitana: WorkerCount={config.WorkerCount}, " +
                              $"MaxQueueSize={config.MaxQueueSize}, " +
                              $"PocetnihPoslova={config.InitialJobs.Count}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Greska pri ucitavanju konfiguracije: {ex.Message}");
            return;
        }

        // 2. Kreiraj sistem (worker niti se pokrecu u konstruktoru)
        using var system = new ProcessingSystem(config);

        // 3. Pretplata na dogadjaje pomocu lambda izraza (zahteva specifikacija)
        system.JobCompleted += (s, e) =>
            Console.WriteLine($"[OK]   {e.Job.Type} {e.Job.Id} -> {e.Result} ({e.Elapsed.TotalMilliseconds:F0}ms)");

        system.JobFailed += (s, e) =>
            Console.WriteLine($"[FAIL] {e.Job.Type} {e.Job.Id} pokusaj={e.Attempt} razlog={e.Reason}");

        // 4. Pokreni producer niti — svaka nasumicno salje nove poslove
        using var producerCts = new CancellationTokenSource();
        var producers = new Task[config.WorkerCount];
        for (int i = 0; i < config.WorkerCount; i++)
        {
            int id = i;
            producers[i] = Task.Run(() => ProducerPetlja(id, system, producerCts.Token));
        }

        Console.WriteLine($"Pokrenuto {config.WorkerCount} producer niti. Pritisni ENTER za zaustavljanje...");
        Console.ReadLine();

        // 5. Zaustavi producer-e i sacekaj da zavrse
        producerCts.Cancel();
        try { await Task.WhenAll(producers); }
        catch (OperationCanceledException) { /* ocekivano */ }

        // 6. Generisi finalni izvestaj pre gašenja
        try
        {
            string reportPath = system.GenerateReport();
            Console.WriteLine($"Izvestaj sacuvan: {reportPath}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Greska pri generisanju izvestaja: {ex.Message}");
        }

        Console.WriteLine("Gasenje sistema...");
    }

    // Producer petlja: svaka nit nasumicno pravi i salje poslove
    private static void ProducerPetlja(int id, ProcessingSystem system, CancellationToken ct)
    {
        var rng = new Random(Environment.TickCount + id * 13);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var job    = NapraviNasumicniPosao(rng);
                var handle = system.Submit(job);

                if (handle is null)
                    Console.WriteLine($"[producer {id}] red je pun — posao odbijen");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[producer {id}] greska: {ex.Message}");
            }

            // Pauza 200-800ms izmedju slanja poslova
            try   { Task.Delay(rng.Next(200, 800), ct).Wait(ct); }
            catch { break; }
        }
    }

    private static Job NapraviNasumicniPosao(Random rng)
    {
        // 50% sanse da je Prime, 50% IO
        if (rng.Next(2) == 0)
        {
            int n    = rng.Next(1_000, 50_000);
            int t    = rng.Next(1, 10);          // bice klampoano na [1,8] u parseru
            int prio = rng.Next(1, 5);
            return new Job(JobType.Prime, $"numbers:{n},threads:{t}", prio);
        }
        else
        {
            // 80% kratki IO (uspevaju), 20% dugi (timeout-uju i bivaju abort-ovani)
            int delay = rng.Next(10) < 8 ? rng.Next(100, 1500) : rng.Next(2500, 5000);
            int prio  = rng.Next(1, 5);
            return new Job(JobType.IO, $"delay:{delay}", prio);
        }
    }
}
