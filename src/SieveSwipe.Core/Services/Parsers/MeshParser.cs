using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services.Parsers;

public static partial class MeshParser
{
    private const int MaxPreviewTriangles = 3000;

    public static MeshPreviewData ParseMesh(string filePath, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        try
        {
            return ext switch
            {
                ".stl" => ParseStl(filePath, cancellationToken),
                ".obj" => ParseObj(filePath, cancellationToken),
                _ => new MeshPreviewData
                {
                    FormatName = ext.TrimStart('.').ToUpperInvariant(),
                    TriangleCount = 0,
                    VertexCount = 0,
                    SizeX = 0,
                    SizeY = 0,
                    SizeZ = 0,
                    SampledTriangles = Array.Empty<Triangle3D>()
                }
            };
        }
        catch (Exception ex)
        {
            return new MeshPreviewData
            {
                FormatName = ext.TrimStart('.').ToUpperInvariant(),
                TriangleCount = 0,
                VertexCount = 0,
                SizeX = 0,
                SizeY = 0,
                SizeZ = 0,
                SampledTriangles = Array.Empty<Triangle3D>(),
                ErrorMessage = ex.Message
            };
        }
    }

    public static StepPreviewData ParseStep(string filePath)
    {
        string? schema = null;
        string? description = null;
        string? originatingSystem = null;
        string? author = null;
        int entityCount = 0;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        var headerBuilder = new StringBuilder();
        bool inHeader = false;
        int lineLimit = 0;
        while (reader.ReadLine() is { } line && lineLimit < 4000)
        {
            lineLimit++;
            var trimmed = line.Trim();
            if (trimmed.StartsWith("HEADER;", StringComparison.OrdinalIgnoreCase))
            {
                inHeader = true;
                continue;
            }
            if (trimmed.StartsWith("ENDSEC;", StringComparison.OrdinalIgnoreCase))
            {
                inHeader = false;
                continue;
            }
            if (inHeader)
            {
                headerBuilder.AppendLine(trimmed);
            }
            else if (trimmed.StartsWith('#'))
            {
                entityCount++;
            }
        }

        // Continue counting remaining '#' entities rapidly if file continues
        while (reader.ReadLine() is { } line)
        {
            if (line.AsSpan().TrimStart().StartsWith("#"))
                entityCount++;
        }

        var header = headerBuilder.ToString();
        var descMatch = StepDescRegex().Match(header);
        if (descMatch.Success)
            description = descMatch.Groups[1].Value.Trim();

        var schemaMatch = StepSchemaRegex().Match(header);
        if (schemaMatch.Success)
            schema = schemaMatch.Groups[1].Value.Trim();

        var nameMatch = StepFileNameRegex().Match(header);
        if (nameMatch.Success)
        {
            author = NullIfEmpty(nameMatch.Groups[1].Value);
            originatingSystem = NullIfEmpty(nameMatch.Groups[2].Value);
        }

        return new StepPreviewData
        {
            Schema = schema,
            Description = description,
            Author = author,
            OriginatingSystem = originatingSystem,
            EntityCount = entityCount
        };
    }

    private static MeshPreviewData ParseStl(string filePath, CancellationToken cancellationToken)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length < 84)
            return ParseAsciiStl(fs, cancellationToken);

        Span<byte> header = stackalloc byte[84];
        int read = fs.Read(header);
        if (read < 84)
            return ParseAsciiStl(fs, cancellationToken);

        uint triCount = BitConverter.ToUInt32(header.Slice(80, 4));
        long expectedBinaryLength = 84L + (long)triCount * 50L;

        // Binary STL matches exact 84 + 50 * N byte size (with slight tolerance for trailing padding)
        bool looksAscii = System.Text.Encoding.ASCII.GetString(header[..5]).Equals("solid", StringComparison.OrdinalIgnoreCase)
                          && expectedBinaryLength != fs.Length;

        if (looksAscii)
        {
            fs.Position = 0;
            return ParseAsciiStl(fs, cancellationToken);
        }

        if (expectedBinaryLength > fs.Length)
        {
            fs.Position = 0;
            return ParseAsciiStl(fs, cancellationToken);
        }

        int stride = Math.Max(1, (int)Math.Ceiling((double)triCount / MaxPreviewTriangles));
        var sampled = new List<Triangle3D>((int)Math.Min(triCount, MaxPreviewTriangles));

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        using var br = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true);
        Span<byte> record = stackalloc byte[50];

        for (uint i = 0; i < triCount; i++)
        {
            if (i % 512 == 0)
                cancellationToken.ThrowIfCancellationRequested();

            int bytesRead = fs.Read(record);
            if (bytesRead < 50)
                break;

            float nx = BitConverter.ToSingle(record[..4]);
            float ny = BitConverter.ToSingle(record.Slice(4, 4));
            float nz = BitConverter.ToSingle(record.Slice(8, 4));

            float x1 = BitConverter.ToSingle(record.Slice(12, 4));
            float y1 = BitConverter.ToSingle(record.Slice(16, 4));
            float z1 = BitConverter.ToSingle(record.Slice(20, 4));

            float x2 = BitConverter.ToSingle(record.Slice(24, 4));
            float y2 = BitConverter.ToSingle(record.Slice(28, 4));
            float z2 = BitConverter.ToSingle(record.Slice(32, 4));

            float x3 = BitConverter.ToSingle(record.Slice(36, 4));
            float y3 = BitConverter.ToSingle(record.Slice(40, 4));
            float z3 = BitConverter.ToSingle(record.Slice(44, 4));

            UpdateBounds(x1, y1, z1, ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ);
            UpdateBounds(x2, y2, z2, ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ);
            UpdateBounds(x3, y3, z3, ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ);

            if (i % stride == 0 && sampled.Count < MaxPreviewTriangles)
            {
                sampled.Add(new Triangle3D(x1, y1, z1, x2, y2, z2, x3, y3, z3, nx, ny, nz));
            }
        }

        return new MeshPreviewData
        {
            FormatName = "Binary STL",
            TriangleCount = (int)Math.Min(triCount, int.MaxValue),
            VertexCount = (int)Math.Min((long)triCount * 3, int.MaxValue),
            SizeX = triCount > 0 ? maxX - minX : 0,
            SizeY = triCount > 0 ? maxY - minY : 0,
            SizeZ = triCount > 0 ? maxZ - minZ : 0,
            SampledTriangles = sampled
        };
    }

    private static MeshPreviewData ParseAsciiStl(Stream stream, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var allTriangles = new List<Triangle3D>();
        var currentVerts = new List<(float X, float Y, float Z)>(3);
        (float NX, float NY, float NZ) currentNormal = (0, 0, 1);

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var trimmed = line.Trim();
            if (trimmed.StartsWith("facet normal", StringComparison.OrdinalIgnoreCase))
            {
                var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 5 &&
                    TryFloat(parts[2], out float nx) &&
                    TryFloat(parts[3], out float ny) &&
                    TryFloat(parts[4], out float nz))
                {
                    currentNormal = (nx, ny, nz);
                }
                currentVerts.Clear();
            }
            else if (trimmed.StartsWith("vertex", StringComparison.OrdinalIgnoreCase))
            {
                var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 4 &&
                    TryFloat(parts[1], out float x) &&
                    TryFloat(parts[2], out float y) &&
                    TryFloat(parts[3], out float z))
                {
                    currentVerts.Add((x, y, z));
                    UpdateBounds(x, y, z, ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ);
                    if (currentVerts.Count == 3)
                    {
                        var v1 = currentVerts[0];
                        var v2 = currentVerts[1];
                        var v3 = currentVerts[2];
                        allTriangles.Add(new Triangle3D(
                            v1.X, v1.Y, v1.Z,
                            v2.X, v2.Y, v2.Z,
                            v3.X, v3.Y, v3.Z,
                            currentNormal.NX, currentNormal.NY, currentNormal.NZ));
                        currentVerts.Clear();
                    }
                }
            }
        }

        var sampled = Downsample(allTriangles, MaxPreviewTriangles);
        return new MeshPreviewData
        {
            FormatName = "ASCII STL",
            TriangleCount = allTriangles.Count,
            VertexCount = allTriangles.Count * 3,
            SizeX = allTriangles.Count > 0 ? maxX - minX : 0,
            SizeY = allTriangles.Count > 0 ? maxY - minY : 0,
            SizeZ = allTriangles.Count > 0 ? maxZ - minZ : 0,
            SampledTriangles = sampled
        };
    }

    private static MeshPreviewData ParseObj(string filePath, CancellationToken cancellationToken)
    {
        var vertices = new List<(float X, float Y, float Z)>();
        var triangles = new List<Triangle3D>();

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        while (reader.ReadLine() is { } line)
        {
            if (vertices.Count % 500 == 0)
                cancellationToken.ThrowIfCancellationRequested();

            var trimmed = line.Trim();
            if (trimmed.StartsWith("v ", StringComparison.Ordinal))
            {
                var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 4 &&
                    TryFloat(parts[1], out float x) &&
                    TryFloat(parts[2], out float y) &&
                    TryFloat(parts[3], out float z))
                {
                    vertices.Add((x, y, z));
                    UpdateBounds(x, y, z, ref minX, ref minY, ref minZ, ref maxX, ref maxY, ref maxZ);
                }
            }
            else if (trimmed.StartsWith("f ", StringComparison.Ordinal))
            {
                var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 4)
                {
                    var faceIdx = new List<int>(parts.Length - 1);
                    for (int i = 1; i < parts.Length; i++)
                    {
                        var slashPos = parts[i].IndexOf('/');
                        var idxText = slashPos >= 0 ? parts[i][..slashPos] : parts[i];
                        if (int.TryParse(idxText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rawIdx))
                        {
                            int resolved = rawIdx > 0 ? rawIdx - 1 : vertices.Count + rawIdx;
                            if (resolved >= 0 && resolved < vertices.Count)
                                faceIdx.Add(resolved);
                        }
                    }

                    // Fan triangulate polygon faces
                    for (int i = 1; i + 1 < faceIdx.Count; i++)
                    {
                        var v1 = vertices[faceIdx[0]];
                        var v2 = vertices[faceIdx[i]];
                        var v3 = vertices[faceIdx[i + 1]];

                        var (nx, ny, nz) = ComputeNormal(v1, v2, v3);
                        triangles.Add(new Triangle3D(
                            v1.X, v1.Y, v1.Z,
                            v2.X, v2.Y, v2.Z,
                            v3.X, v3.Y, v3.Z,
                            nx, ny, nz));
                    }
                }
            }
        }

        return new MeshPreviewData
        {
            FormatName = "Wavefront OBJ",
            TriangleCount = triangles.Count,
            VertexCount = vertices.Count,
            SizeX = vertices.Count > 0 ? maxX - minX : 0,
            SizeY = vertices.Count > 0 ? maxY - minY : 0,
            SizeZ = vertices.Count > 0 ? maxZ - minZ : 0,
            SampledTriangles = Downsample(triangles, MaxPreviewTriangles)
        };
    }

    private static List<Triangle3D> Downsample(List<Triangle3D> all, int maxCount)
    {
        if (all.Count <= maxCount)
            return all;

        int stride = Math.Max(1, (int)Math.Ceiling((double)all.Count / maxCount));
        var result = new List<Triangle3D>(maxCount);
        for (int i = 0; i < all.Count && result.Count < maxCount; i += stride)
            result.Add(all[i]);
        return result;
    }

    private static (float NX, float NY, float NZ) ComputeNormal(
        (float X, float Y, float Z) a,
        (float X, float Y, float Z) b,
        (float X, float Y, float Z) c)
    {
        float ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
        float vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
        float nx = uy * vz - uz * vy;
        float ny = uz * vx - ux * vz;
        float nz = ux * vy - uy * vx;
        float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        return len > 1e-6f ? (nx / len, ny / len, nz / len) : (0, 0, 1);
    }

    private static void UpdateBounds(
        float x, float y, float z,
        ref float minX, ref float minY, ref float minZ,
        ref float maxX, ref float maxY, ref float maxZ)
    {
        if (x < minX) minX = x;
        if (y < minY) minY = y;
        if (z < minZ) minZ = z;
        if (x > maxX) maxX = x;
        if (y > maxY) maxY = y;
        if (z > maxZ) maxZ = z;
    }

    private static bool TryFloat(string s, out float value) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static string? NullIfEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex(@"FILE_DESCRIPTION\s*\(\s*\(\s*'([^']*)'", RegexOptions.IgnoreCase)]
    private static partial Regex StepDescRegex();

    [GeneratedRegex(@"FILE_SCHEMA\s*\(\s*\(\s*'([^']*)'", RegexOptions.IgnoreCase)]
    private static partial Regex StepSchemaRegex();

    [GeneratedRegex(@"FILE_NAME\s*\([^,]*,[^,]*,\s*\(\s*'([^']*)'\s*\)\s*,\s*\([^)]*\)\s*,\s*'[^']*'\s*,\s*'([^']*)'", RegexOptions.IgnoreCase)]
    private static partial Regex StepFileNameRegex();
}
