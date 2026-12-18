using System.Numerics;
using Millbrook.Roads;

namespace Millbrook.Tests;

/// <summary>Writes a top-down debug picture (PPM) of roads, lots and cars.</summary>
public static class DebugDraw
{
    public static void Write(City c, string path, Vector2 min, Vector2 max, int px = 1400)
    {
        float scale = px / (max.X - min.X);
        int w = px, h = (int)((max.Y - min.Y) * scale);
        var img = new byte[w * h * 3];
        void Put(Vector2 p, byte r, byte g, byte b, int rad = 0)
        {
            int x = (int)((p.X - min.X) * scale), y = (int)((p.Y - min.Y) * scale);
            for (int dy = -rad; dy <= rad; dy++) for (int dx = -rad; dx <= rad; dx++)
            {
                int xx = x + dx, yy = y + dy;
                if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                int i = (yy * w + xx) * 3; img[i] = r; img[i + 1] = g; img[i + 2] = b;
            }
        }
        void Line(Vector2 a, Vector2 b, byte r, byte g, byte bl)
        {
            int n = (int)(Vector2.Distance(a, b) * scale) + 1;
            for (int i = 0; i <= n; i++) Put(Vector2.Lerp(a, b, i / (float)n), r, g, bl);
        }
        for (int yy = 0; yy < h; yy++)
            for (int xx = 0; xx < w; xx++)
            {
                var wp = new Vector2(min.X + xx / scale, min.Y + yy / scale);
                int i = (yy * w + xx) * 3;
                if (c.Terrain.IsWater(wp)) { img[i] = 40; img[i + 1] = 80; img[i + 2] = 160; continue; }
                float ht = c.Terrain.HeightAt(wp), sl = c.Terrain.Slope(wp);
                byte g = (byte)Math.Clamp(60 + ht * 2, 40, 200);
                img[i] = (byte)(sl > 0.25f ? 110 : 40); img[i + 1] = g; img[i + 2] = 45;
            }
        // grid every 100 m
        for (float gx = MathF.Ceiling(min.X / 100) * 100; gx < max.X; gx += 100) Line(new(gx, min.Y), new(gx, max.Y), 70, 70, gx % 500 == 0 ? (byte)255 : (byte)120);
        for (float gy = MathF.Ceiling(min.Y / 100) * 100; gy < max.Y; gy += 100) Line(new(min.X, gy), new(max.X, gy), 70, 70, gy % 500 == 0 ? (byte)255 : (byte)120);
        foreach (var lot in c.Zones.Lots.Where(l => l.Alive))
            for (int k = 0; k < 4; k++) Line(lot.Corners[k], lot.Corners[(k + 1) % 4], 90, 110, 90);
        foreach (var l in c.Lanes.Lanes)
        {
            var col = l.IsConnector ? ((byte)70, (byte)70, (byte)90) : ((byte)120, (byte)120, (byte)130);
            for (int k = 0; k < l.Path.P.Length - 1; k++) Line(l.Path.P[k], l.Path.P[k + 1], col.Item1, col.Item2, col.Item3);
        }
        foreach (var n in c.Roads.Nodes.Where(n => n.Alive))
        {
            var col = n.Control switch { JunctionControl.Lights => ((byte)255, (byte)200, (byte)0), JunctionControl.Priority => ((byte)200, (byte)200, (byte)255), JunctionControl.Roundabout => ((byte)255, (byte)120, (byte)255), _ => ((byte)90, (byte)90, (byte)90) };
            Put(n.Pos, col.Item1, col.Item2, col.Item3, 1);
        }
        foreach (var v in c.Traffic.Vehicles.Where(v => v.Alive))
        {
            c.Traffic.Pose(v, out var p, out _, out _);
            byte r = v.Speed < 0.5f ? (byte)255 : (byte)60, g = v.Speed < 0.5f ? (byte)40 : (byte)230;
            if (v.Stuck > 60) { r = 255; g = 0; }
            Put(p, r, g, 40, v.Stuck > 60 ? 2 : 1);
        }
        using var f = File.Create(path);
        var header = System.Text.Encoding.ASCII.GetBytes($"P6\n{w} {h}\n255\n");
        f.Write(header); f.Write(img);
    }
}
