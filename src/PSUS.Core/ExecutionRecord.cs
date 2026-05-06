namespace PSUS;

// Da li je posao uspesno zavrsen ili prekinut (abort).
public enum JobOutcome
{
    Completed, // posao je zavrsen u roku
    Aborted    // posao je propao 3 puta i odustalo se
}

// Snimak ishoda jednog posla. Cuva se u listi i koristi za generisanje izvestaja.
// "record" je C# shortcut za nepromenjive klase sa automatskim poredjenjem.
public sealed record ExecutionRecord(
    Guid JobId,
    JobType Type,
    JobOutcome Outcome,
    TimeSpan Duration,   // koliko je trajalo izvrsavanje
    DateTime FinishedAt);
