using System.Collections.Concurrent;
using System.Xml.Linq;

namespace PSUS;

// Generiše XML izvestaje iz liste zavrsenih poslova koristeći LINQ.
// Cuva poslednjih 10 izvestaja u fajlovima report_0.xml ... report_9.xml.
// Kada se napravi 11. izvestaj, prepisuje report_0.xml (najstariji).
public sealed class ReportGenerator
{
    private readonly string _outputFolder;
    private int _counter; // pracenje koji fajl sledeci prepisujemo
    public const int MaxReports = 10;

    public ReportGenerator(string outputFolder)
    {
        _outputFolder = outputFolder ?? throw new ArgumentNullException(nameof(outputFolder));
        if (!Directory.Exists(_outputFolder))
            Directory.CreateDirectory(_outputFolder);
    }

    // Generise izvestaj i vraca putanju upisanog fajla.
    public string Generate(IEnumerable<ExecutionRecord> records)
    {
        // ToList() da bismo mogli da iteriramo vise puta bez problema.
        var lista = records.ToList();

        // LINQ upit 1: broj uspesno izvrsenih poslova po tipu
        var executedByType = lista
            .Where(r => r.Outcome == JobOutcome.Completed)
            .GroupBy(r => r.Type)
            .Select(g => new { Type = g.Key, Count = g.Count() })
            .ToList();

        // LINQ upit 2: prosecno vreme izvrsavanja po tipu (samo uspesni)
        var avgByType = lista
            .Where(r => r.Outcome == JobOutcome.Completed)
            .GroupBy(r => r.Type)
            .Select(g => new { Type = g.Key, AvgMs = g.Average(r => r.Duration.TotalMilliseconds) })
            .ToList();

        // LINQ upit 3: broj neuspesnih poslova po tipu, sortirano po tipu
        var failedByType = lista
            .Where(r => r.Outcome == JobOutcome.Aborted)
            .GroupBy(r => r.Type)
            .Select(g => new { Type = g.Key, Count = g.Count() })
            .OrderBy(x => x.Type)
            .ToList();

        // Gradimo XML strukturu
        var doc = new XDocument(
            new XElement("Izvestaj",
                new XAttribute("VremePravljenja", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")),
                new XElement("IzvrsenoPoTipu",
                    executedByType.Select(x =>
                        new XElement("Stavka",
                            new XAttribute("Tip", x.Type),
                            new XAttribute("Broj", x.Count)))),
                new XElement("ProsecnoVremePoTipu",
                    avgByType.Select(x =>
                        new XElement("Stavka",
                            new XAttribute("Tip", x.Type),
                            new XAttribute("ProsekMs", x.AvgMs.ToString("F2",
                                System.Globalization.CultureInfo.InvariantCulture))))),
                new XElement("NeuspesniPoTipu",
                    failedByType.Select(x =>
                        new XElement("Stavka",
                            new XAttribute("Tip", x.Type),
                            new XAttribute("Broj", x.Count))))
            )
        );

        // Rotacija: _counter % 10 daje slot 0..9
        // Interlocked.Increment je thread-safe nacin za uvecavanje brojaca.
        int slot = Interlocked.Increment(ref _counter) - 1;
        string filePath = Path.Combine(_outputFolder, $"report_{slot % MaxReports}.xml");
        doc.Save(filePath);
        return filePath;
    }
}
