using System.Collections.Concurrent;
using System.Diagnostics;
using PSUS.Jobs;

namespace PSUS;

// Glavni servis sistema. Prima poslove, stavlja ih u red po prioritetu,
// izvrsava ih asinhrono na worker nitima, retry-uje ako potraje predugo.
//
// Arhitektura: Producer-Consumer
//   - Producenti (Program.cs) pozivaju Submit() i stavljaju poslove u red
//   - Worker niti (pokrenute u konstruktoru) vadju poslove i izvrsavaju ih
//   - Red je zasticen lock-om i ogranicen na MaxQueueSize
public sealed class ProcessingSystem : IDisposable
{
    // ── Konfiguracija ─────────────────────────────────────────────────────────
    private readonly int _maxQueueSize;
    public TimeSpan JobTimeout  { get; init; } = TimeSpan.FromSeconds(2); // 2s po specu
    public int MaxAttempts      { get; init; } = 3;                       // 3 pokusaja

    // ── Red sa prioritetima ───────────────────────────────────────────────────
    // PriorityQueue: manji broj priority = ranije izlazi iz reda.
    // Koristimo (priority, redni_broj) kao kljuc da bismo unutar istog prioriteta
    // ocuvali FIFO redosled (stariji posao izlazi pre).
    private readonly PriorityQueue<Job, (int priority, long seq)> _queue = new();
    private readonly object _queueLock = new(); // stitimo red od race condition-a
    private long _seqCounter;  // monotono raste, daje FIFO redosled
    private int _currentSize;  // broj poslova u redu

    // ── Sinhronizacija worker niti ────────────────────────────────────────────
    // SemaphoreSlim kao "zvono": Release() kada dodje novi posao,
    // WaitAsync() blokira worker dok nema nista za raditi.
    private readonly SemaphoreSlim _hasWork = new(0);

    // ── Idempotentnost i registar poslova ─────────────────────────────────────
    // _handles: Id -> JobHandle; sprečava duplikate (isti Id = isti handle)
    private readonly ConcurrentDictionary<Guid, JobHandle> _handles = new();
    // _jobsById: Id -> Job; za GetJob() metodu
    private readonly ConcurrentDictionary<Guid, Job> _jobsById = new();

    // ── Statistika za izvestaje ───────────────────────────────────────────────
    private readonly ConcurrentBag<ExecutionRecord> _executions = new();

    // ── Dogadjaji ─────────────────────────────────────────────────────────────
    public event EventHandler<JobCompletedEventArgs>? JobCompleted;
    public event EventHandler<JobFailedEventArgs>?    JobFailed;

    // ── Logger i izvestaji ────────────────────────────────────────────────────
    private readonly EventLogger     _logger;
    private readonly ReportGenerator _reportGen;
    private readonly Timer           _reportTimer;

    // ── Gasenje ───────────────────────────────────────────────────────────────
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly List<Task> _workerTasks = new();
    private int _disposed;

    public ProcessingSystem(SystemConfig config, string? workDir = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        _maxQueueSize = config.MaxQueueSize;

        workDir ??= AppContext.BaseDirectory;
        _logger    = new EventLogger(Path.Combine(workDir, "logs", "events.log"));
        _reportGen = new ReportGenerator(Path.Combine(workDir, "reports"));

        // Ucitavamo pocetne poslove iz XML konfiguracije pre paljenja workera.
        foreach (var job in config.InitialJobs)
            TryEnqueue(job);

        // Pokrecemo N worker niti (N = WorkerCount iz config-a).
        for (int i = 0; i < config.WorkerCount; i++)
        {
            int workerId = i;
            _workerTasks.Add(Task.Run(() => WorkerLoop(workerId, _shutdownCts.Token)));
        }

        // Timer koji svakog minuta generise izvestaj.
        _reportTimer = new Timer(
            _ => SafeReport(),
            null,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(1));
    }

    // ── Javni API ─────────────────────────────────────────────────────────────

    // Predaje posao sistemu. Vraca JobHandle ako je uspesno primljen,
    // ili null ako je red pun.
    public JobHandle? Submit(Job job)
    {
        ArgumentNullException.ThrowIfNull(job);
        ObjectDisposedException.ThrowIf(_disposed != 0, nameof(ProcessingSystem));
        return TryEnqueue(job);
    }

    private JobHandle? TryEnqueue(Job job)
    {
        // Idempotentnost: ako posao sa ovim Id-om vec postoji, vrati postojeci handle.
        if (_handles.TryGetValue(job.Id, out var existing))
            return existing;

        var newHandle = new JobHandle(job.Id);
        // TryAdd je atomicno — ako dva thread-a pokusaju istovremeno, samo jedan pobedi.
        if (!_handles.TryAdd(job.Id, newHandle))
            return _handles[job.Id]; // drugi thread je vec dodao

        lock (_queueLock)
        {
            // Provera: da li je red pun?
            if (_currentSize >= _maxQueueSize)
            {
                _handles.TryRemove(job.Id, out _); // povucemo nazad jer ne stavljamo u red
                return null; // odbijamo posao
            }

            _jobsById[job.Id] = job;
            // Ubacujemo u prioritetni red sa (priority, redni_broj) kao kljucem.
            _queue.Enqueue(job, (job.Priority, Interlocked.Increment(ref _seqCounter)));
            _currentSize++;
        }

        // Budimo jednog worker-a koji ceka.
        _hasWork.Release();
        return newHandle;
    }

    // Vraca prvih N poslova iz reda po prioritetu (bez vadjena iz reda).
    public IEnumerable<Job> GetTopJobs(int n)
    {
        if (n <= 0) return Enumerable.Empty<Job>();

        lock (_queueLock)
        {
            return _queue.UnorderedItems
                .OrderBy(x => x.Priority.priority)
                .ThenBy(x => x.Priority.seq)
                .Take(n)
                .Select(x => x.Element)
                .ToArray();
        }
    }

    // Vraca Job objekat po Id-u. null ako nije pronadjen.
    public Job? GetJob(Guid id) =>
        _jobsById.TryGetValue(id, out var job) ? job : null;

    // Koliko poslova trenutno ceka u redu.
    public int PendingCount
    {
        get { lock (_queueLock) return _currentSize; }
    }

    // Snapshot svih zapisa (za izvestaje i testove).
    public IReadOnlyCollection<ExecutionRecord> Executions => _executions.ToArray();

    // Rucno generisanje izvestaja (poziva se i na kraju programa).
    public string GenerateReport() => _reportGen.Generate(_executions);

    // ── Worker petlja ─────────────────────────────────────────────────────────

    private async Task WorkerLoop(int workerId, CancellationToken shutdown)
    {
        while (!shutdown.IsCancellationRequested)
        {
            // Cekamo dok ne stigne novi posao ili dok se sistem ne ugasi.
            try { await _hasWork.WaitAsync(shutdown).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            // Vadimo posao sa najvecim prioritetom iz reda.
            Job? job = null;
            lock (_queueLock)
            {
                if (_queue.TryDequeue(out var dequeued, out _))
                {
                    job = dequeued;
                    _currentSize--;
                }
            }

            if (job is null) continue; // red bio prazan (race condition), pokusaj ponovo

            await ExecuteWithRetry(job, shutdown).ConfigureAwait(false);
        }
    }

    // ── Izvrsavanje sa retry i timeout-om ─────────────────────────────────────

    private async Task ExecuteWithRetry(Job job, CancellationToken shutdown)
    {
        if (!_handles.TryGetValue(job.Id, out var handle)) return;

        Exception? lastException = null;
        TimeSpan ukupnoVreme = TimeSpan.Zero;

        for (int pokusaj = 1; pokusaj <= MaxAttempts; pokusaj++)
        {
            if (shutdown.IsCancellationRequested) break;

            // Kreiramo token koji ce se otkazati za 2 sekunde.
            // CreateLinkedTokenSource znaci: otkaze se ako prodje 2s ILI ako se sistem ugasi.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
            timeoutCts.CancelAfter(JobTimeout);

            var sat = Stopwatch.StartNew();
            try
            {
                // Task.Run pokrece posao na thread pool-u.
                int rezultat = await Task.Run(
                    () => RunJob(job, timeoutCts.Token), timeoutCts.Token
                ).ConfigureAwait(false);
                sat.Stop();
                ukupnoVreme += sat.Elapsed;

                // Uspeh — belezimo, zavrsavamo handle, emitujemo dogadjaj.
                _executions.Add(new ExecutionRecord(
                    job.Id, job.Type, JobOutcome.Completed, sat.Elapsed, DateTime.Now));

                handle.Complete(rezultat);
                EmitCompleted(job, rezultat, sat.Elapsed);
                _ = _logger.WriteAsync("COMPLETED", job.Id, rezultat);
                return; // izlazimo iz petlje — posao zavrsen
            }
            catch (Exception ex) when (ex is OperationCanceledException
                                       && shutdown.IsCancellationRequested)
            {
                // Sistem se gasi — tiho izlazimo, ne tretiramo kao gresku.
                return;
            }
            catch (Exception ex)
            {
                sat.Stop();
                ukupnoVreme += sat.Elapsed;
                lastException = ex;

                string razlog = ex is OperationCanceledException ? "TIMEOUT" : "GRESKA";
                EmitFailed(job, pokusaj, razlog, ex);
                _ = _logger.WriteAsync("FAILED", job.Id, $"pokusaj={pokusaj} razlog={razlog}");

                if (pokusaj == MaxAttempts)
                {
                    // Iscrpili smo sve pokusaje — ABORT.
                    _executions.Add(new ExecutionRecord(
                        job.Id, job.Type, JobOutcome.Aborted, ukupnoVreme, DateTime.Now));
                    _ = _logger.WriteAsync("ABORT", job.Id, $"posle {MaxAttempts} pokusaja");
                    handle.Abort(lastException);
                    return;
                }
                // Inace: nastavljamo na sledeci pokusaj.
            }
        }
    }

    private static int RunJob(Job job, CancellationToken ct) => job.Type switch
    {
        JobType.Prime => PrimeJob.Execute(job.Payload, ct),
        JobType.IO    => IOJob.Execute(job.Payload, ct),
        _             => throw new NotSupportedException($"Nepoznat tip: {job.Type}")
    };

    // ── Event helpers ─────────────────────────────────────────────────────────

    private void EmitCompleted(Job job, int result, TimeSpan elapsed)
    {
        try { JobCompleted?.Invoke(this, new JobCompletedEventArgs(job, result, elapsed)); }
        catch { /* greska u subscriberu ne sme da rusi worker */ }
    }

    private void EmitFailed(Job job, int attempt, string reason, Exception ex)
    {
        try { JobFailed?.Invoke(this, new JobFailedEventArgs(job, attempt, reason, ex)); }
        catch { /* isto */ }
    }

    private void SafeReport()
    {
        try { _reportGen.Generate(_executions); }
        catch { /* timer thread ne sme da puca */ }
    }

    // ── Gasenje sistema ───────────────────────────────────────────────────────

    public void Dispose()
    {
        // Interlocked.Exchange osigurava da Dispose radimo tacno jednom.
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try { _reportTimer.Dispose(); } catch { }
        try { _shutdownCts.Cancel();  } catch { }

        // Cekamo da svi worker-i zavrse (max 5 sekundi).
        try { Task.WaitAll(_workerTasks.ToArray(), TimeSpan.FromSeconds(5)); } catch { }

        _hasWork.Dispose();
        _shutdownCts.Dispose();
        _logger.Dispose();
    }
}

// ── Event argument klase ──────────────────────────────────────────────────────

public sealed class JobCompletedEventArgs : EventArgs
{
    public Job Job         { get; }
    public int Result      { get; }
    public TimeSpan Elapsed { get; }
    public JobCompletedEventArgs(Job job, int result, TimeSpan elapsed)
    { Job = job; Result = result; Elapsed = elapsed; }
}

public sealed class JobFailedEventArgs : EventArgs
{
    public Job Job         { get; }
    public int Attempt     { get; }
    public string Reason   { get; }
    public Exception Exception { get; }
    public JobFailedEventArgs(Job job, int attempt, string reason, Exception ex)
    { Job = job; Attempt = attempt; Reason = reason; Exception = ex; }
}
