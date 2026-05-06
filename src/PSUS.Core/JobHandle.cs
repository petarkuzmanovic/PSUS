namespace PSUS;

// "Tiket" koji Submit vraca pozivaocu.
// Pozivalac moze da uradi: int rezultat = await handle.Result;
// i dobice broj kad posao zavrsi, ili JobAbortedException ako posao propadne.
public sealed class JobHandle
{
    // TaskCompletionSource je "daljinski upravljac" za Task<int>.
    // Mi ga drzimo i odlucujemo kada i sa cime da ga zavrsimo.
    private readonly TaskCompletionSource<int> _tcs;

    public Guid Id { get; }

    // Svaki put kad neko procita Result, dobije isti Task koji ceka na TCS.
    public Task<int> Result => _tcs.Task;

    public JobHandle(Guid id)
    {
        Id  = id;
        // RunContinuationsAsynchronously: kad Task zavrsi, kod koji ga ceka
        // se ne izvrsava na worker niti nego na thread pool-u (bezbednije).
        _tcs = new TaskCompletionSource<int>(
            TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Poziva ProcessingSystem kada posao uspesno zavrsi.
    // internal = moze da poziva samo kod unutar istog projekta.
    internal bool Complete(int result) => _tcs.TrySetResult(result);

    // Poziva ProcessingSystem kada posao propadne posle svih pokusaja.
    internal bool Abort(Exception? inner = null)
    {
        var ex = new JobAbortedException(Id, inner);
        return _tcs.TrySetException(ex);
    }
}
