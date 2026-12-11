using System.Diagnostics;
using Avalonia.Media.Imaging;

namespace SieveSwipe.Linux;

/// <summary>The desktop's own thumbnail of a file, from its cache or from an installed thumbnailer.</summary>
internal static class Thumbnail
{
    private static readonly string[] ThumbnailerFolders =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "thumbnailers"),
        "/usr/local/share/thumbnailers",
        "/usr/share/thumbnailers"
    ];

    public static Bitmap? TryLoad(string path)
    {
        try
        {
            var info = Run("gio", ["info", "-a", "standard::content-type,thumbnail::path", "--", path]).Split('\n');
            string? Value(string key) => info.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(key + ": "))?[(key.Length + 2)..];

            if (Value("thumbnail::path") is { } cached && File.Exists(cached))
                return new Bitmap(cached);
            return Value("standard::content-type") is { } type ? Generate(path, type) : null;
        }
        catch
        {
            return null; // a thumbnail is a nicety; the caller has a plain message to show instead
        }
    }

    private static Bitmap? Generate(string path, string type)
    {
        foreach (var file in ThumbnailerFolders.Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.thumbnailer")))
        {
            var lines = File.ReadAllLines(file);
            string? Value(string key) => lines.FirstOrDefault(l => l.StartsWith(key + "="))?[(key.Length + 1)..];

            if (Value("MimeType")?.Split(';').Contains(type) != true || Value("Exec") is not { } exec)
                continue;

            var folder = Directory.CreateTempSubdirectory("sieveswipe-");
            try
            {
                var output = Path.Combine(folder.FullName, "thumbnail.png");
                var command = exec.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(a => a
                    .Replace("%s", "800").Replace("%o", output).Replace("%u", new UriBuilder("file", "") { Path = path }.Uri.AbsoluteUri).Replace("%i", path)).ToArray();
                Run(command[0], command[1..]);
                if (File.Exists(output))
                    return new Bitmap(output);
            }
            finally
            {
                folder.Delete(recursive: true);
            }
        }
        return null;
    }

    private static string Run(string program, string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEndAsync();
        if (process.WaitForExit(10_000))
            return output.Result;
        process.Kill(entireProcessTree: true);
        throw new TimeoutException();
    }
}
