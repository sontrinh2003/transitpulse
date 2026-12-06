using System.IO.Compression;
using System.Text.RegularExpressions;

namespace TransitPulse.Importer;

public sealed class GtfsImportException(string message) : Exception(message);

/// <summary>
/// Transport Victoria's GTFS Schedule layout: one folder per mode (2 = metro train, 3 = tram, 4 = bus),
/// each holding either the .txt files or one inner zip. The whole thing may itself be a folder, a .zip
/// file, or an https:// URL to a .zip.
/// </summary>
public interface IGtfsSource : IDisposable
{
    bool HasMode(int folder);
    TextReader? OpenFile(int folder, string fileName);
}

public static partial class GtfsSource
{
    public static async Task<IGtfsSource> OpenAsync(string source, CancellationToken ct = default)
    {
        if (source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var temp = Path.Combine(Path.GetTempPath(), $"gtfs-{Guid.NewGuid():N}.zip");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            await using (var response = await http.GetStreamAsync(source, ct))
            await using (var file = File.Create(temp))
                await response.CopyToAsync(file, ct);
            return new ZipSource(temp, deleteOnDispose: true);
        }
        if (Directory.Exists(source)) return new FolderSource(source);
        if (File.Exists(source)) return new ZipSource(source, deleteOnDispose: false);
        throw new GtfsImportException($"GTFS source not found: {source}");
    }

    private sealed class FolderSource(string root) : IGtfsSource
    {
        private readonly Dictionary<int, ZipArchive> _inner = [];

        public bool HasMode(int folder) => Directory.Exists(Path.Combine(root, folder.ToString()));

        public TextReader? OpenFile(int folder, string fileName)
        {
            var dir = Path.Combine(root, folder.ToString());
            var path = Path.Combine(dir, fileName);
            if (File.Exists(path)) return new StreamReader(path);

            if (!_inner.TryGetValue(folder, out var zip))
            {
                var innerZip = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.zip").FirstOrDefault() : null;
                if (innerZip is null) return null;
                _inner[folder] = zip = ZipFile.OpenRead(innerZip);
            }
            return InnerReader(zip, fileName);
        }

        public void Dispose()
        {
            foreach (var zip in _inner.Values) zip.Dispose();
        }
    }

    private sealed partial class ZipSource : IGtfsSource
    {
        private readonly string _path;
        private readonly bool _deleteOnDispose;
        private readonly ZipArchive _outer;
        private readonly Dictionary<int, (string TempFile, ZipArchive Zip)> _inner = [];

        public ZipSource(string path, bool deleteOnDispose)
        {
            _path = path;
            _deleteOnDispose = deleteOnDispose;
            _outer = ZipFile.OpenRead(path);
        }

        public bool HasMode(int folder) => _outer.Entries.Any(e => ModeOf(e.FullName) == folder);

        public TextReader? OpenFile(int folder, string fileName)
        {
            var direct = _outer.Entries.FirstOrDefault(e =>
                ModeOf(e.FullName) == folder && e.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase));
            if (direct is not null) return new StreamReader(direct.Open());

            if (!_inner.TryGetValue(folder, out var inner))
            {
                var entry = _outer.Entries.FirstOrDefault(e =>
                    ModeOf(e.FullName) == folder && e.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
                if (entry is null) return null;
                // Inner zips can be large (bus); extract to disk rather than memory.
                var temp = Path.Combine(Path.GetTempPath(), $"gtfs-{folder}-{Guid.NewGuid():N}.zip");
                entry.ExtractToFile(temp);
                _inner[folder] = inner = (temp, ZipFile.OpenRead(temp));
            }
            return InnerReader(inner.Zip, fileName);
        }

        public void Dispose()
        {
            foreach (var (temp, zip) in _inner.Values)
            {
                zip.Dispose();
                File.Delete(temp);
            }
            _outer.Dispose();
            if (_deleteOnDispose) File.Delete(_path);
        }

        // Matches "2/stops.txt", "2/google_transit.zip" and "gtfs/2/stops.txt".
        private static int? ModeOf(string entryPath)
        {
            var m = ModeFolder().Match(entryPath.Replace('\\', '/'));
            return m.Success ? int.Parse(m.Groups[1].Value) : null;
        }

        [GeneratedRegex(@"(?:^|/)(\d+)/[^/]+$")]
        private static partial Regex ModeFolder();
    }

    private static TextReader? InnerReader(ZipArchive zip, string fileName)
    {
        var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        return entry is null ? null : new StreamReader(entry.Open());
    }
}
