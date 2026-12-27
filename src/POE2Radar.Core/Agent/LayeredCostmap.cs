using System.Numerics;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.Agent;

public enum CostmapLayerKind
{
    StaticWall,
    WildPack,
    GroundDegen,
    BurstTelegraph,
}

public readonly record struct CostSample(
    float WallClearance,
    float WildPackCost,
    float GroundDegenCost,
    float BurstCost)
{
    public float TotalDangerCost => WildPackCost + GroundDegenCost + BurstCost + (WallClearance < 3f ? (3f - WallClearance) * 0.4f : 0f);
    public bool IsLethal => WallClearance <= 0f || BurstCost >= 1.0f;
}

public sealed class LayeredCostmap
{
    private readonly int _originX;
    private readonly int _originY;
    private readonly int _width;
    private readonly int _height;
    private readonly byte[] _wallClearance;
    private readonly float[] _wildPackCost;
    private readonly float[] _groundDegenCost;
    private readonly float[] _burstCost;

    public int OriginX => _originX;
    public int OriginY => _originY;
    public int Width => _width;
    public int Height => _height;

    private LayeredCostmap(int originX, int originY, int width, int height, byte[] wallClearance)
    {
        _originX = originX;
        _originY = originY;
        _width = width;
        _height = height;
        _wallClearance = wallClearance;
        var len = width * height;
        _wildPackCost = new float[len];
        _groundDegenCost = new float[len];
        _burstCost = new float[len];
    }

    public static LayeredCostmap Build(AgentFrame frame, int halfExtent = 64, float wildPackRadius = 18f)
    {
        var cx = (int)MathF.Round(frame.PlayerGrid.X);
        var cy = (int)MathF.Round(frame.PlayerGrid.Y);
        var originX = cx - halfExtent;
        var originY = cy - halfExtent;
        var size = halfExtent * 2 + 1;
        var wall = ComputeWallClearance(frame.Terrain, originX, originY, size, size);
        var map = new LayeredCostmap(originX, originY, size, size, wall);
        map.UpdateDynamicLayers(frame, wildPackRadius);
        return map;
    }

    public void UpdateDynamicLayers(AgentFrame frame, float wildPackRadius = 18f)
    {
        Array.Clear(_wildPackCost);
        Array.Clear(_groundDegenCost);
        Array.Clear(_burstCost);

        for (int i = 0; i < frame.Hostiles.Count; i++)
        {
            var h = frame.Hostiles[i];
            if (h.IsBoss)
                continue;
            var r = MathF.Min(wildPackRadius, 22f);
            StampRadial(_wildPackCost, h.Grid, r, 0.85f);
        }

        for (int i = 0; i < frame.Hazards.Count; i++)
        {
            var ph = frame.Hazards[i];
            var target = ph.Kind is ProjectedHazardKind.BurstTelegraph or ProjectedHazardKind.BossAction or ProjectedHazardKind.Projectile or ProjectedHazardKind.ChasingActor
                ? _burstCost
                : _groundDegenCost;
            var peak = target == _burstCost ? Math.Clamp(ph.Hazard.ThreatWeight / 2.2f, 1.0f, 2.5f) : Math.Clamp(ph.Hazard.ThreatWeight / 2.5f, 0.45f, 1.4f);
            StampHazard(target, ph.Hazard, peak);
        }
    }

    public bool TryToCell(Vector2 grid, out int lx, out int ly)
    {
        lx = (int)MathF.Round(grid.X) - _originX;
        ly = (int)MathF.Round(grid.Y) - _originY;
        return (uint)lx < (uint)_width && (uint)ly < (uint)_height;
    }

    public CostSample Sample(Vector2 grid)
    {
        if (!TryToCell(grid, out var lx, out var ly))
            return new CostSample(0f, 0f, 0f, 0f);
        var idx = ly * _width + lx;
        return new CostSample(_wallClearance[idx], _wildPackCost[idx], _groundDegenCost[idx], _burstCost[idx]);
    }

    public float SampleLayer(Vector2 grid, CostmapLayerKind layer)
    {
        var s = Sample(grid);
        return layer switch
        {
            CostmapLayerKind.StaticWall => s.WallClearance,
            CostmapLayerKind.WildPack => s.WildPackCost,
            CostmapLayerKind.GroundDegen => s.GroundDegenCost,
            CostmapLayerKind.BurstTelegraph => s.BurstCost,
            _ => 0f,
        };
    }

    public Vector2? FindSafestAnchor(Vector2 center, float minRadius, float maxRadius, int stride = 4)
    {
        var step = Math.Max(1, stride);
        var minR2 = minRadius * minRadius;
        var maxR2 = maxRadius * maxRadius;
        Vector2? best = null;
        var bestScore = float.NegativeInfinity;

        for (int ly = 2; ly < _height - 2; ly += step)
        {
            for (int lx = 2; lx < _width - 2; lx += step)
            {
                var idx = ly * _width + lx;
                var wc = _wallClearance[idx];
                if (wc < 3)
                    continue;
                var gx = _originX + lx;
                var gy = _originY + ly;
                var dx = gx - center.X;
                var dy = gy - center.Y;
                var d2 = dx * dx + dy * dy;
                if (d2 < minR2 || d2 > maxR2)
                    continue;
                var score = MathF.Min(wc, 14f) * 0.45f
                    - _burstCost[idx] * 12f
                    - _groundDegenCost[idx] * 6f
                    - _wildPackCost[idx] * 4f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new Vector2(gx, gy);
                }
            }
        }
        return best;
    }

    private void StampRadial(float[] layer, Vector2 center, float radius, float peak)
    {
        var r = MathF.Max(1f, radius);
        var rInt = (int)MathF.Ceiling(r);
        var cx = (int)MathF.Round(center.X) - _originX;
        var cy = (int)MathF.Round(center.Y) - _originY;
        var minX = Math.Max(0, cx - rInt);
        var maxX = Math.Min(_width - 1, cx + rInt);
        var minY = Math.Max(0, cy - rInt);
        var maxY = Math.Min(_height - 1, cy + rInt);
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                var d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d > r) continue;
                var falloff = 1f - (d / r);
                var val = peak * (0.35f + 0.65f * falloff);
                var idx = y * _width + x;
                if (val > layer[idx])
                    layer[idx] = val;
            }
        }
    }

    private void StampHazard(float[] layer, GroundHazard h, float peak)
    {
        var pad = 2.5f;
        var boundR = h.Shape == HazardShapeKind.Line
            ? MathF.Max(h.Length, h.Radius) + pad
            : h.Radius + pad;
        var rInt = Math.Min(_width, (int)MathF.Ceiling(boundR));
        var cx = (int)MathF.Round(h.Grid.X) - _originX;
        var cy = (int)MathF.Round(h.Grid.Y) - _originY;
        var minX = Math.Max(0, cx - rInt);
        var maxX = Math.Min(_width - 1, cx + rInt);
        var minY = Math.Max(0, cy - rInt);
        var maxY = Math.Min(_height - 1, cy + rInt);
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                var pt = new Vector2(_originX + x, _originY + y);
                var clr = WorldModel.ComputeHazardClearance(pt, h);
                if (clr > pad) continue;
                var val = clr <= 0f ? peak : peak * (1f - clr / pad) * 0.65f;
                var idx = y * _width + x;
                layer[idx] += val;
            }
        }
    }

    private static byte[] ComputeWallClearance(Poe2Live.TerrainData? terrain, int originX, int originY, int w, int h)
    {
        var dist = new byte[w * h];
        if (terrain is null)
        {
            Array.Fill(dist, (byte)16);
            return dist;
        }

        const byte inf = 250;
        for (int y = 0; y < h; y++)
        {
            var gy = originY + y;
            for (int x = 0; x < w; x++)
            {
                var gx = originX + x;
                dist[y * w + x] = terrain.IsWalkable(gx, gy) ? inf : (byte)0;
            }
        }

        for (int y = 1; y < h - 1; y++)
        {
            for (int x = 1; x < w - 1; x++)
            {
                var idx = y * w + x;
                if (dist[idx] == 0) continue;
                var m = Math.Min(Math.Min(dist[idx - 1], dist[idx - w]), Math.Min(dist[idx - w - 1], dist[idx - w + 1]));
                var cand = (byte)Math.Min(inf, m + 1);
                if (cand < dist[idx]) dist[idx] = cand;
            }
        }

        for (int y = h - 2; y >= 1; y--)
        {
            for (int x = w - 2; x >= 1; x--)
            {
                var idx = y * w + x;
                if (dist[idx] == 0) continue;
                var m = Math.Min(Math.Min(dist[idx + 1], dist[idx + w]), Math.Min(dist[idx + w - 1], dist[idx + w + 1]));
                var cand = (byte)Math.Min(inf, m + 1);
                if (cand < dist[idx]) dist[idx] = cand;
            }
        }

        return dist;
    }
}
