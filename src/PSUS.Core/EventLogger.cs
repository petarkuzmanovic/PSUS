namespace PSUS;

// Asinhroni logger — upisuje dogadjaje u tekstualni fajl.
// SemaphoreSlim(1,1) osigurava da samo jedna nit u isto vreme pise u fajl,
// ali bez blokiranja — await ceka bez zauzimanja niti.
public sealed class EventLogger : IDisposable
{
    private readonly string _filePath;
    // Semafor sa maksimalno 1 slobodnim mestom — funkcionise kao mutex za pisanje.
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private bool _disposed;

    public EventLogger(string filePath)
    {
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        // Ako folder ne postoji, kreiramo ga automatski.
        var folder = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
            Directory.CreateDirectory(folder);
    }

    // Upisuje jedan red u fajl u formatu:
    // [yyyy-MM-dd HH:mm:ss.fff] [STATUS] JobId, Rezultat
    public async Task WriteAsync(string status, Guid jobId, object? result)
    {
        if (_disposed) return;

        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{status}] {jobId}, {result}{Environment.NewLine}";

        // Cekamo da semafor bude slobodan (bez blokiranja niti).
        try { await _writeLock.WaitAsync().ConfigureAwait(false); }
        catch (ObjectDisposedException) { return; }

        try
        {
            if (_disposed) return;
            await File.AppendAllTextAsync(_filePath, line).ConfigureAwait(false);
        }
        catch
        {
            // Logger ne sme da rusi sistem — greske pri pisanju se gute.
        }
        finally
        {
            try { _writeLock.Release(); } catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writeLock.Dispose();
    }
}
