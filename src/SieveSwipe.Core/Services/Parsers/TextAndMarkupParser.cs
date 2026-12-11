using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml.Linq;

namespace SieveSwipe.Core.Services.Parsers;

public sealed record TextPreviewResult(
    string Content,
    int DisplayedLines,
    bool IsTruncated,
    bool IsBinary);

public static class TextAndMarkupParser
{
    public const int DefaultMaxLines = 100;
    private const int MaxBytesToInspect = 128 * 1024;
    private const int MaxBytesToRead = 1024 * 1024;

    public static TextPreviewResult ReadPreview(string filePath, string extension, int maxLines = DefaultMaxLines)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        // Quick binary check on initial bytes
        int probeLen = (int)Math.Min(4096, fs.Length);
        if (probeLen > 0)
        {
            byte[] probe = new byte[probeLen];
            int read = fs.Read(probe, 0, probeLen);
            int nullCount = 0;
            for (int i = 0; i < read; i++)
            {
                if (probe[i] == 0)
                    nullCount++;
            }

            // Allow UTF-16 BOM files, otherwise treat repeated NUL bytes as binary
            bool hasUtf16Bom = read >= 2 && ((probe[0] == 0xFF && probe[1] == 0xFE) || (probe[0] == 0xFE && probe[1] == 0xFF));
            if (!hasUtf16Bom && nullCount > 2)
                return new TextPreviewResult(string.Empty, 0, false, IsBinary: true);

            fs.Position = 0;
        }

        // For JSON or XML under 128 KB, attempt pretty formatting before taking the first 100 lines
        var ext = extension.ToLowerInvariant();
        if (fs.Length <= MaxBytesToInspect && ext is ".json" or ".xml" or ".xaml" or ".csproj" or ".props" or ".targets" or ".manifest")
        {
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var fullText = reader.ReadToEnd();
            var formatted = TryFormatStructuredText(fullText, ext);
            return SliceLines(formatted, maxLines);
        }

        var sb = new StringBuilder();
        int lineCount = 0;
        bool truncated = false;
        // Bounded read: a huge file without line breaks would otherwise be pulled into memory as one line.
        var buffer = new byte[(int)Math.Min(fs.Length, MaxBytesToRead)];
        int length = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        bool cutOff = fs.Length > length;
        using var lineReader = new StreamReader(new MemoryStream(buffer, 0, length), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        while (lineReader.ReadLine() is { } line)
        {
            if (lineCount >= maxLines)
            {
                truncated = true;
                break;
            }

            if (line.Length > 1000)
                line = line[..1000] + " …";

            sb.AppendLine(line);
            lineCount++;
        }

        return new TextPreviewResult(sb.ToString().TrimEnd('\r', '\n'), lineCount, truncated || cutOff, IsBinary: false);
    }

    public static string TryFormatStructuredText(string content, string ext)
    {
        try
        {
            if (ext == ".json")
            {
                using var doc = JsonDocument.Parse(content, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });
                return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }

            if (ext is ".xml" or ".xaml" or ".csproj" or ".props" or ".targets" or ".manifest")
            {
                var xdoc = XDocument.Parse(content, LoadOptions.PreserveWhitespace);
                return xdoc.ToString();
            }
        }
        catch
        {
            // Fall back to original raw text if malformed
        }

        return content;
    }

    public static TextPreviewResult SliceLines(string text, int maxLines = DefaultMaxLines)
    {
        using var sr = new StringReader(text);
        var sb = new StringBuilder();
        int count = 0;
        bool truncated = false;
        while (sr.ReadLine() is { } line)
        {
            if (count >= maxLines)
            {
                truncated = true;
                break;
            }
            if (line.Length > 1000)
                line = line[..1000] + " …";
            sb.AppendLine(line);
            count++;
        }

        return new TextPreviewResult(sb.ToString().TrimEnd('\r', '\n'), count, truncated, IsBinary: false);
    }
}
