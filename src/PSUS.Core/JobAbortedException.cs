namespace PSUS;

// Ovaj exception se baca iz handle.Result kada posao propadne
// nakon svih retry pokusaja (3 puta).
// Pozivalac ga hvata sa: catch (JobAbortedException ex) { ... }
public sealed class JobAbortedException : Exception
{
    // Cuva Id posla koji je propao, korisno za logovanje.
    public Guid JobId { get; }

    public JobAbortedException(Guid jobId, Exception? inner = null)
        : base($"Job {jobId} je prekinut nakon iscrpljivanja svih pokusaja.", inner)
    {
        JobId = jobId;
    }
}
