using System.Xml.Linq;

namespace PSUS;

// Konfiguracija sistema ucitana iz SystemConfig.xml.
public sealed class SystemConfig
{
    public int WorkerCount  { get; init; }
    public int MaxQueueSize { get; init; }
    public IReadOnlyList<Job> InitialJobs { get; init; } = Array.Empty<Job>();

    // Ucitava konfiguraciju iz XML fajla.
    // Baca InvalidDataException ako fajl nije ispravan.
    public static SystemConfig Load(string path)
    {
        var doc  = XDocument.Load(path);
        var root = doc.Root ?? throw new InvalidDataException("SystemConfig root element nedostaje.");

        // Citamo WorkerCount i MaxQueueSize iz XML tagova
        int workers = int.Parse(root.Element("WorkerCount")?.Value
            ?? throw new InvalidDataException("WorkerCount nedostaje."));
        int maxQ = int.Parse(root.Element("MaxQueueSize")?.Value
            ?? throw new InvalidDataException("MaxQueueSize nedostaje."));

        if (workers <= 0) throw new InvalidDataException("WorkerCount mora biti veci od 0.");
        if (maxQ    <= 0) throw new InvalidDataException("MaxQueueSize mora biti veci od 0.");

        // Ucitavamo pocetne poslove iz <Jobs> sekcije
        var jobs     = new List<Job>();
        var jobsNode = root.Element("Jobs");
        if (jobsNode != null)
        {
            foreach (var elem in jobsNode.Elements("Job"))
            {
                var typeStr  = elem.Attribute("Type")?.Value
                    ?? throw new InvalidDataException("Job Type nedostaje.");
                var payload  = elem.Attribute("Payload")?.Value
                    ?? throw new InvalidDataException("Job Payload nedostaje.");
                var prioStr  = elem.Attribute("Priority")?.Value
                    ?? throw new InvalidDataException("Job Priority nedostaje.");

                // Konvertujemo string "Prime"/"IO" u enum vrednost
                if (!Enum.TryParse<JobType>(typeStr, ignoreCase: true, out var jobType))
                    throw new InvalidDataException($"Nepoznat tip posla: {typeStr}");

                jobs.Add(new Job(jobType, payload, int.Parse(prioStr)));
            }
        }

        return new SystemConfig
        {
            WorkerCount  = workers,
            MaxQueueSize = maxQ,
            InitialJobs  = jobs
        };
    }
}
