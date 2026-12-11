using System.IO;

namespace AgriMunim.Desktop.Services;

/// <summary>One file per day, so a crash leaves evidence the owner can hand over.</summary>
public sealed class AppLogger
{
    private const int MaxMessageLength = 4_000;
    private const long MaxFileBytes = 1_000_000;
    private const int FilesToKeep = 7;

    private readonly object _gate = new();

    public AppLogger(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
    }

    public string Folder { get; }

    public void Info(string source, string message) => Write("INFO", source, message);

    public void Error(string source, string message) => Write("ERROR", source, message);

    private void Write(string level, string source, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {source}: {Trim(message)}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                var path = Path.Combine(Folder, $"agrimunim-{DateTime.Now:yyyy-MM-dd}.log");
                RollIfLarge(path);
                File.AppendAllText(path, line);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string Trim(string message)
    {
        if (string.IsNullOrEmpty(message)) return string.Empty;
        return message.Length <= MaxMessageLength ? message : message[..MaxMessageLength] + " ... (rest cut)";
    }

    private void RollIfLarge(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < MaxFileBytes) return;

        var stamp = $"{DateTime.Now:yyyy-MM-dd-HHmmss}";
        var rolled = Path.Combine(Folder, $"agrimunim-{stamp}.log");
        for (var attempt = 1; File.Exists(rolled); attempt++)
        {
            rolled = Path.Combine(Folder, $"agrimunim-{stamp}-{attempt}.log");
        }

        File.Move(path, rolled);
        PruneOldFiles();
    }

    private void PruneOldFiles()
    {
        var files = new DirectoryInfo(Folder).GetFiles("agrimunim-*.log");
        if (files.Length <= FilesToKeep) return;

        foreach (var file in files.OrderByDescending(file => file.LastWriteTimeUtc).Skip(FilesToKeep))
        {
            try
            {
                file.Delete();
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
