using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services;

public static class MeshRasterizer
{
    public const int Width = 640;
    public const int Height = 400;

    public static byte[] RenderToBgraPixels(MeshPreviewData mesh, bool isDarkTheme)
    {
        var pixels = new byte[Width * Height * 4];

        byte bgR = isDarkTheme ? (byte)28 : (byte)245;
        byte bgG = isDarkTheme ? (byte)30 : (byte)247;
        byte bgB = isDarkTheme ? (byte)36 : (byte)251;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = bgB;
            pixels[i + 1] = bgG;
            pixels[i + 2] = bgR;
            pixels[i + 3] = 255;
        }

        if (mesh.SampledTriangles.Count == 0)
            return pixels;

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        foreach (var t in mesh.SampledTriangles)
        {
            Update(t.X1, t.Y1, t.Z1);
            Update(t.X2, t.Y2, t.Z2);
            Update(t.X3, t.Y3, t.Z3);
        }

        float cx = (minX + maxX) * 0.5f;
        float cy = (minY + maxY) * 0.5f;
        float cz = (minZ + maxZ) * 0.5f;

        // Isometric view angles (yaw 35 deg, pitch 25 deg)
        const float yaw = 0.61f;
        const float pitch = 0.44f;
        float cosY = MathF.Cos(yaw), sinY = MathF.Sin(yaw);
        float cosP = MathF.Cos(pitch), sinP = MathF.Sin(pitch);

        // Project once to compute 2D bounding box for auto-fit scale
        var projected = new (float X1, float Y1, float Z1, float X2, float Y2, float Z2, float X3, float Y3, float Z3, float Shade)[mesh.SampledTriangles.Count];
        float pMinX = float.MaxValue, pMaxX = float.MinValue;
        float pMinY = float.MaxValue, pMaxY = float.MinValue;

        for (int i = 0; i < mesh.SampledTriangles.Count; i++)
        {
            var t = mesh.SampledTriangles[i];
            var p1 = Project(t.X1 - cx, t.Y1 - cy, t.Z1 - cz);
            var p2 = Project(t.X2 - cx, t.Y2 - cy, t.Z2 - cz);
            var p3 = Project(t.X3 - cx, t.Y3 - cy, t.Z3 - cz);

            pMinX = MathF.Min(pMinX, MathF.Min(p1.X, MathF.Min(p2.X, p3.X)));
            pMaxX = MathF.Max(pMaxX, MathF.Max(p1.X, MathF.Max(p2.X, p3.X)));
            pMinY = MathF.Min(pMinY, MathF.Min(p1.Y, MathF.Min(p2.Y, p3.Y)));
            pMaxY = MathF.Max(pMaxY, MathF.Max(p1.Y, MathF.Max(p2.Y, p3.Y)));

            var (rnx, rny, rnz) = RotateNormal(t.NX, t.NY, t.NZ);
            float shade = Math.Clamp(0.32f + 0.68f * MathF.Abs(rnx * 0.35f + rny * 0.45f + rnz * 0.82f), 0.25f, 1.0f);
            float depth = (p1.Z + p2.Z + p3.Z) / 3f;

            projected[i] = (p1.X, p1.Y, depth, p2.X, p2.Y, p2.Z, p3.X, p3.Y, p3.Z, shade);
        }

        float spanX = MathF.Max(1e-4f, pMaxX - pMinX);
        float spanY = MathF.Max(1e-4f, pMaxY - pMinY);
        float scale = MathF.Min((Width - 64f) / spanX, (Height - 64f) / spanY);
        float midX = (pMinX + pMaxX) * 0.5f;
        float midY = (pMinY + pMaxY) * 0.5f;

        // Painter's sort back-to-front by centroid depth
        Array.Sort(projected, (a, b) => a.Z1.CompareTo(b.Z1));

        byte gridColorR = isDarkTheme ? (byte)45 : (byte)222;
        byte gridColorG = isDarkTheme ? (byte)48 : (byte)226;
        byte gridColorB = isDarkTheme ? (byte)58 : (byte)234;
        for (int gx = 40; gx < Width; gx += 40)
            DrawLine(pixels, gx, 0, gx, Height - 1, gridColorR, gridColorG, gridColorB, 140);
        for (int gy = 40; gy < Height; gy += 40)
            DrawLine(pixels, 0, gy, Width - 1, gy, gridColorR, gridColorG, gridColorB, 140);

        byte edgeR = isDarkTheme ? (byte)130 : (byte)24;
        byte edgeG = isDarkTheme ? (byte)200 : (byte)96;
        byte edgeB = isDarkTheme ? (byte)255 : (byte)184;

        foreach (var tri in projected)
        {
            int x1 = (int)(Width * 0.5f + (tri.X1 - midX) * scale);
            int y1 = (int)(Height * 0.5f - (tri.Y1 - midY) * scale);
            int x2 = (int)(Width * 0.5f + (tri.X2 - midX) * scale);
            int y2 = (int)(Height * 0.5f - (tri.Y2 - midY) * scale);
            int x3 = (int)(Width * 0.5f + (tri.X3 - midX) * scale);
            int y3 = (int)(Height * 0.5f - (tri.Y3 - midY) * scale);

            byte fillR = (byte)(64 * tri.Shade);
            byte fillG = (byte)(145 * tri.Shade);
            byte fillB = (byte)(230 * tri.Shade);

            FillTriangle(pixels, x1, y1, x2, y2, x3, y3, fillR, fillG, fillB);
            if (projected.Length <= 1500)
            {
                DrawLine(pixels, x1, y1, x2, y2, edgeR, edgeG, edgeB, 180);
                DrawLine(pixels, x2, y2, x3, y3, edgeR, edgeG, edgeB, 180);
                DrawLine(pixels, x3, y3, x1, y1, edgeR, edgeG, edgeB, 180);
            }
        }

        return pixels;

        void Update(float x, float y, float z)
        {
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (z < minZ) minZ = z;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
            if (z > maxZ) maxZ = z;
        }

        (float X, float Y, float Z) Project(float x, float y, float z)
        {
            float rx = x * cosY - z * sinY;
            float rz = x * sinY + z * cosY;
            float ry = y * cosP - rz * sinP;
            float rz2 = y * sinP + rz * cosP;
            return (rx, ry, rz2);
        }

        (float X, float Y, float Z) RotateNormal(float x, float y, float z)
        {
            float rx = x * cosY - z * sinY;
            float rz = x * sinY + z * cosY;
            float ry = y * cosP - rz * sinP;
            float rz2 = y * sinP + rz * cosP;
            return (rx, ry, rz2);
        }
    }

    private static void FillTriangle(byte[] pixels, int x1, int y1, int x2, int y2, int x3, int y3, byte r, byte g, byte b)
    {
        int minX = Math.Max(0, Math.Min(x1, Math.Min(x2, x3)));
        int maxX = Math.Min(Width - 1, Math.Max(x1, Math.Max(x2, x3)));
        int minY = Math.Max(0, Math.Min(y1, Math.Min(y2, y3)));
        int maxY = Math.Min(Height - 1, Math.Max(y1, Math.Max(y2, y3)));

        int area = Edge(x1, y1, x2, y2, x3, y3);
        if (area == 0)
            return;

        bool ccw = area > 0;
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                int w0 = Edge(x2, y2, x3, y3, x, y);
                int w1 = Edge(x3, y3, x1, y1, x, y);
                int w2 = Edge(x1, y1, x2, y2, x, y);

                if (ccw ? (w0 >= 0 && w1 >= 0 && w2 >= 0) : (w0 <= 0 && w1 <= 0 && w2 <= 0))
                {
                    int idx = (y * Width + x) * 4;
                    pixels[idx] = b;
                    pixels[idx + 1] = g;
                    pixels[idx + 2] = r;
                    pixels[idx + 3] = 255;
                }
            }
        }
    }

    private static int Edge(int ax, int ay, int bx, int by, int cx, int cy) =>
        (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);

    private static void DrawLine(byte[] pixels, int x0, int y0, int x1, int y1, byte r, byte g, byte b, byte alpha)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        int steps = 0;

        while (steps++ < Width + Height)
        {
            if (x0 >= 0 && x0 < Width && y0 >= 0 && y0 < Height)
            {
                int idx = (y0 * Width + x0) * 4;
                float a = alpha / 255f;
                pixels[idx] = (byte)(pixels[idx] * (1 - a) + b * a);
                pixels[idx + 1] = (byte)(pixels[idx + 1] * (1 - a) + g * a);
                pixels[idx + 2] = (byte)(pixels[idx + 2] * (1 - a) + r * a);
                pixels[idx + 3] = 255;
            }

            if (x0 == x1 && y0 == y1)
                break;

            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }
}
