using PSUS;
using PSUS.Jobs;
using Xunit;

namespace PSUS.Tests;

// Svaki test prati isti obrazac:
//   1. Pripremi ulaz
//   2. Pozovi metodu
//   3. Proveri rezultat sa Assert

public class JobTests
{
    [Fact]
    public void Job_Konstruktor_PostavljaSvaPolja()
    {
        var job = new Job(JobType.Prime, "numbers:100,threads:2", 5);

        Assert.Equal(JobType.Prime, job.Type);
        Assert.Equal("numbers:100,threads:2", job.Payload);
        Assert.Equal(5, job.Priority);
        Assert.NotEqual(Guid.Empty, job.Id); // mora biti pravi Guid
    }

    [Fact]
    public async Task JobHandle_Complete_VracaRezultat()
    {
        var handle = new JobHandle(Guid.NewGuid());
        handle.Complete(42);

        int result = await handle.Result;

        Assert.Equal(42, result);
    }

    [Fact]
    public async Task JobHandle_Abort_BacaJobAbortedException()
    {
        var handle = new JobHandle(Guid.NewGuid());
        handle.Abort();

        await Assert.ThrowsAsync<JobAbortedException>(async () => await handle.Result);
    }

    [Fact]
    public void JobAbortedException_CuvaJobId()
    {
        var id = Guid.NewGuid();
        var ex = new JobAbortedException(id);

        Assert.Equal(id, ex.JobId);
    }
}

public class PrimeJobTests
{
    [Fact]
    public void PrimeJob_ProstiDo10_Ima4()
    {
        // Prosti <= 10 su: 2, 3, 5, 7 — ukupno 4
        int result = PrimeJob.Execute("numbers:10,threads:1", CancellationToken.None);

        Assert.Equal(4, result);
    }

    [Fact]
    public void PrimeJob_ProstiDo100_Ima25()
    {
        // Standardna referenca: 25 prostih <= 100
        int result = PrimeJob.Execute("numbers:100,threads:2", CancellationToken.None);

        Assert.Equal(25, result);
    }

    [Fact]
    public void PrimeJob_ParseUnderscore_Radi()
    {
        // "10_000" treba da se parsira kao 10000; prostih <= 10000 ima 1229
        int result = PrimeJob.Execute("numbers:10_000,threads:2", CancellationToken.None);

        Assert.Equal(1229, result);
    }

    [Fact]
    public void PrimeJob_KlampovanjeNiti_Na8()
    {
        // Specifikacija zahteva da se broj niti klampuje na [1, 8]
        var (_, threads) = PrimeJob.ParsePayload("numbers:100,threads:100");

        Assert.Equal(8, threads);
    }

    [Fact]
    public void PrimeJob_KlampovanjeNiti_Na1()
    {
        var (_, threads) = PrimeJob.ParsePayload("numbers:100,threads:0");

        Assert.Equal(1, threads);
    }

    [Fact]
    public void PrimeJob_IstiBrojBezObziraNaBrojNiti()
    {
        // Paralelizacija ne sme da menja rezultat
        int a = PrimeJob.Execute("numbers:5_000,threads:1", CancellationToken.None);
        int b = PrimeJob.Execute("numbers:5_000,threads:4", CancellationToken.None);

        Assert.Equal(a, b);
    }
}

public class IOJobTests
{
    [Fact]
    public void IOJob_VracaBrojIzmedju0I100()
    {
        int result = IOJob.Execute("delay:10", CancellationToken.None);

        Assert.InRange(result, 0, 100);
    }

    [Fact]
    public void IOJob_ParseUnderscore_Radi()
    {
        int delay = IOJob.ParsePayload("delay:1_000");

        Assert.Equal(1000, delay);
    }
}

public class SystemConfigTests : IDisposable
{
    private readonly string _xmlPath;

    public SystemConfigTests()
    {
        _xmlPath = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.xml");
        File.WriteAllText(_xmlPath, """
            <?xml version="1.0" encoding="utf-8"?>
            <SystemConfig>
              <WorkerCount>3</WorkerCount>
              <MaxQueueSize>50</MaxQueueSize>
              <Jobs>
                <Job Type="Prime" Payload="numbers:100,threads:2" Priority="1"/>
                <Job Type="IO" Payload="delay:500" Priority="2"/>
              </Jobs>
            </SystemConfig>
            """);
    }

    public void Dispose()
    {
        if (File.Exists(_xmlPath)) File.Delete(_xmlPath);
    }

    [Fact]
    public void Config_UcitavaWorkerCountIMaxQueueSize()
    {
        var config = SystemConfig.Load(_xmlPath);

        Assert.Equal(3, config.WorkerCount);
        Assert.Equal(50, config.MaxQueueSize);
    }

    [Fact]
    public void Config_UcitavaSvePocetnePoslove()
    {
        var config = SystemConfig.Load(_xmlPath);

        Assert.Equal(2, config.InitialJobs.Count);
    }
}

public class ProcessingSystemTests
{
    // Pomocna metoda za pravljenje jednostavne konfiguracije u testovima
    private static SystemConfig PravaConfig(int workers = 2, int maxQ = 100) => new()
    {
        WorkerCount  = workers,
        MaxQueueSize = maxQ,
        InitialJobs  = Array.Empty<Job>()
    };

    [Fact]
    public async Task Submit_PrimeJob_ZavrsiSaTacnimBrojem()
    {
        using var system = new ProcessingSystem(PravaConfig());

        var job    = new Job(JobType.Prime, "numbers:100,threads:2", 1);
        var handle = system.Submit(job);

        Assert.NotNull(handle);
        int result = await handle!.Result.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(25, result); // 25 prostih <= 100
    }

    [Fact]
    public async Task Submit_IOJob_VracaBrojUOpsegu()
    {
        using var system = new ProcessingSystem(PravaConfig());

        var handle = system.Submit(new Job(JobType.IO, "delay:30", 1));

        Assert.NotNull(handle);
        int result = await handle!.Result.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.InRange(result, 0, 100);
    }

    [Fact]
    public void Submit_IstiIdDvaPuta_VracaIstHandle()
    {
        // Idempotentnost: drugi Submit sa istim Id-om vraca isti handle
        using var system = new ProcessingSystem(PravaConfig());

        var id    = Guid.NewGuid();
        var job1  = new Job(id, JobType.IO, "delay:50", 1);
        var job2  = new Job(id, JobType.IO, "delay:50", 1);

        var handle1 = system.Submit(job1);
        var handle2 = system.Submit(job2);

        Assert.Same(handle1, handle2); // mora biti isti objekat u memoriji
    }

    [Fact]
    public void Submit_RedJePun_VracaNull()
    {
        // Kada je red pun, novi posao se odbija (vraca null)
        using var system = new ProcessingSystem(PravaConfig(workers: 0, maxQ: 2));

        system.Submit(new Job(JobType.IO, "delay:9999", 1));
        system.Submit(new Job(JobType.IO, "delay:9999", 1));

        var odbijen = system.Submit(new Job(JobType.IO, "delay:9999", 1));

        Assert.Null(odbijen);
    }

    [Fact]
    public void GenerateReport_PraviXmlFajl()
    {
        using var system = new ProcessingSystem(PravaConfig());

        string path = system.GenerateReport();

        Assert.True(File.Exists(path));
        Assert.EndsWith(".xml", path);
    }

    [Fact]
    public void GetJob_PositaniId_VracaJob()
    {
        using var system = new ProcessingSystem(PravaConfig());
        var job = new Job(JobType.IO, "delay:10", 1);
        system.Submit(job);

        var nadjen = system.GetJob(job.Id);

        Assert.NotNull(nadjen);
        Assert.Equal(job.Id, nadjen!.Id);
    }

    [Fact]
    public void GetJob_NepoznatiId_VracaNull()
    {
        using var system = new ProcessingSystem(PravaConfig());

        Assert.Null(system.GetJob(Guid.NewGuid()));
    }

    [Fact]
    public void GetTopJobs_VracaPoReduPrioriteta()
    {
        // Koristimo 0 worker-a da poslovi ostanu u redu i ne budu izvrseni
        using var system = new ProcessingSystem(PravaConfig(workers: 0, maxQ: 50));

        system.Submit(new Job(JobType.IO, "delay:1", 3));
        system.Submit(new Job(JobType.IO, "delay:1", 1));
        system.Submit(new Job(JobType.IO, "delay:1", 2));

        var top = system.GetTopJobs(3).ToList();

        Assert.Equal(3, top.Count);
        Assert.Equal(1, top[0].Priority); // najmanji broj = najveci prioritet
        Assert.Equal(2, top[1].Priority);
        Assert.Equal(3, top[2].Priority);
    }

    [Fact]
    public async Task TimeoutJob_BivaAbortiran()
    {
        using var system = new ProcessingSystem(new SystemConfig
        {
            WorkerCount = 1,
            MaxQueueSize = 10,
            InitialJobs = Array.Empty<Job>()
        })
        {
            JobTimeout = TimeSpan.FromMilliseconds(50) // skrati timeout
        };

        var job = new Job(JobType.IO, "delay:500", 1); // traje duže od timeout-a

        var handle = system.Submit(job);

        await Assert.ThrowsAsync<JobAbortedException>(async () =>
            await handle!.Result.WaitAsync(TimeSpan.FromSeconds(2))
        );
    }
    [Fact]
    public async Task NepoznatJobType_BacaException()
    {
        using var system = new ProcessingSystem(PravaConfig());

        var job = new Job((JobType)999, "x", 1);

        var handle = system.Submit(job);

        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await handle!.Result
        );
    }
    [Fact]
    public void GetTopJobs_Nula_VracaPrazno()
    {
        using var system = new ProcessingSystem(PravaConfig(workers: 0));

        var result = system.GetTopJobs(0);

        Assert.Empty(result);
    }
    [Fact]
    public void JobCompletedEventArgs_PostavljaPolja()
    {
        var job = new Job(JobType.IO, "delay:10", 1);
        var args = new JobCompletedEventArgs(job, 42, TimeSpan.FromMilliseconds(100));
        Assert.Equal(job, args.Job);
        Assert.Equal(42, args.Result);
    }

    [Fact]
    public void JobFailedEventArgs_PostavljaPolja()
    {
        var job = new Job(JobType.IO, "delay:10", 1);
        var ex = new Exception("test");
        var args = new JobFailedEventArgs(job, 1, "TIMEOUT", ex);
        Assert.Equal(job, args.Job);
        Assert.Equal("TIMEOUT", args.Reason);
    }
    [Fact]
    public void ReportGenerator_Rotacija_PrepisujeNajstariji()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var gen = new ReportGenerator(dir);
        for (int i = 0; i < 12; i++)
            gen.Generate(Array.Empty<ExecutionRecord>());
        int count = Directory.GetFiles(dir, "*.xml").Length;
        Assert.Equal(10, count);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void ExecutionRecord_CuvaPolja()
    {
        var id = Guid.NewGuid();
        var rec = new ExecutionRecord(id, JobType.Prime, JobOutcome.Completed,
                                      TimeSpan.FromSeconds(1), DateTime.Now);
        Assert.Equal(id, rec.JobId);
        Assert.Equal(JobType.Prime, rec.Type);
        Assert.Equal(JobOutcome.Completed, rec.Outcome);
    }
}
