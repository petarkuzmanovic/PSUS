namespace PSUS;

// Jedan industrijski zadatak koji se salje sistemu.
// Priority: manji broj = veci prioritet (1 se obradjuje pre 5).
public sealed class Job
{
    public Guid Id       { get; init; } = Guid.NewGuid();
    public JobType Type  { get; init; }
    public string Payload { get; init; } = string.Empty;
    public int Priority  { get; init; }

    // Prazan konstruktor — za slucajeve inicijalizacije po poljima
    public Job() { }

    // Glavni konstruktor — kreira nov posao sa automatskim Id-om
    public Job(JobType type, string payload, int priority)
    {
        Type     = type;
        Payload  = payload;
        Priority = priority;
    }

    // Konstruktor za slucaj kad hocemo da zadamo konkretan Id
    // (npr. pri ucitavanju posla koji vec postoji)
    public Job(Guid id, JobType type, string payload, int priority)
    {
        Id       = id;
        Type     = type;
        Payload  = payload;
        Priority = priority;
    }

    public override string ToString() =>
        $"Job({Id:N}, {Type}, priority={Priority}, payload=\"{Payload}\")";
}
