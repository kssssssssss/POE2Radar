namespace POE2Radar.Core.Geometry;

public readonly record struct ProjectedPoint(int ClientX, int ClientY, int ScreenX, int ScreenY, bool OnScreen);

public static class CameraProjection
{
    public const float GridToWorld = 250f / 23f;
    public const float WorldToGrid = 1f / GridToWorld;

    public static ProjectedPoint WorldToScreen(
        double wx,
        double wy,
        double wz,
        float[]? cameraMatrix,
        int windowX,
        int windowY,
        int windowWidth,
        int windowHeight)
    {
        if (cameraMatrix == null || cameraMatrix.Length < 16 || windowWidth <= 0 || windowHeight <= 0)
            return new ProjectedPoint(0, 0, 0, 0, false);

        var cw = (float)(wx * cameraMatrix[3] + wy * cameraMatrix[7] + wz * cameraMatrix[11] + cameraMatrix[15]);
        if (!(cw > 0.001f) || !float.IsFinite(cw))
            return new ProjectedPoint(0, 0, 0, 0, false);

        var cx = (float)(wx * cameraMatrix[0] + wy * cameraMatrix[4] + wz * cameraMatrix[8] + cameraMatrix[12]);
        var cy = (float)(wx * cameraMatrix[1] + wy * cameraMatrix[5] + wz * cameraMatrix[9] + cameraMatrix[13]);
        if (!float.IsFinite(cx) || !float.IsFinite(cy))
            return new ProjectedPoint(0, 0, 0, 0, false);

        var sx = (int)Math.Round((cx / cw / 2f + 0.5f) * windowWidth);
        var sy = (int)Math.Round((0.5f - cy / cw / 2f) * windowHeight);
        var onScreen = sx >= 0 && sx <= windowWidth && sy >= 0 && sy <= windowHeight;
        return new ProjectedPoint(sx, sy, windowX + sx, windowY + sy, onScreen);
    }

    public static ProjectedPoint GridToScreen(
        double gx,
        double gy,
        double wz,
        float[]? cameraMatrix,
        int windowX,
        int windowY,
        int windowWidth,
        int windowHeight)
    {
        return WorldToScreen(
            gx * GridToWorld,
            gy * GridToWorld,
            wz,
            cameraMatrix,
            windowX,
            windowY,
            windowWidth,
            windowHeight);
    }

    public static (double GridX, double GridY)? ScreenToGridApprox(
        int screenX,
        int screenY,
        double playerGridX,
        double playerGridY,
        double playerWorldZ,
        float[]? cameraMatrix,
        int windowX,
        int windowY,
        int windowWidth,
        int windowHeight)
    {
        if (cameraMatrix == null || cameraMatrix.Length < 16 || windowWidth <= 0 || windowHeight <= 0)
            return null;

        var clientX = (double)(screenX - windowX);
        var clientY = (double)(screenY - windowY);

        var ndcX = (clientX / windowWidth - 0.5) * 2.0;
        var ndcY = (0.5 - clientY / windowHeight) * 2.0;

        var a11 = cameraMatrix[0] - ndcX * cameraMatrix[3];
        var a12 = cameraMatrix[4] - ndcX * cameraMatrix[7];
        var b1 = -((cameraMatrix[8] - ndcX * cameraMatrix[11]) * playerWorldZ + (cameraMatrix[12] - ndcX * cameraMatrix[15]));

        var a21 = cameraMatrix[1] - ndcY * cameraMatrix[3];
        var a22 = cameraMatrix[5] - ndcY * cameraMatrix[7];
        var b2 = -((cameraMatrix[9] - ndcY * cameraMatrix[11]) * playerWorldZ + (cameraMatrix[13] - ndcY * cameraMatrix[15]));

        var det = a11 * a22 - a12 * a21;
        if (Math.Abs(det) > 1e-12)
        {
            var wx = (b1 * a22 - a12 * b2) / det;
            var wy = (a11 * b2 - b1 * a21) / det;
            var cw = wx * cameraMatrix[3] + wy * cameraMatrix[7] + playerWorldZ * cameraMatrix[11] + cameraMatrix[15];
            if (cw > 0.001 && double.IsFinite(wx) && double.IsFinite(wy))
                return (wx * WorldToGrid, wy * WorldToGrid);
        }

        if (!TryProjectGridContinuous(playerGridX, playerGridY, playerWorldZ, cameraMatrix, windowWidth, windowHeight, out var p0x, out var p0y))
            return null;

        const double eps = 1.0;
        if (!TryProjectGridContinuous(playerGridX + eps, playerGridY, playerWorldZ, cameraMatrix, windowWidth, windowHeight, out var pxx, out var pxy) ||
            !TryProjectGridContinuous(playerGridX, playerGridY + eps, playerWorldZ, cameraMatrix, windowWidth, windowHeight, out var pyx, out var pyy))
            return null;

        var j11 = (pxx - p0x) / eps;
        var j12 = (pyx - p0x) / eps;
        var j21 = (pxy - p0y) / eps;
        var j22 = (pyy - p0y) / eps;
        var detJ = j11 * j22 - j12 * j21;
        if (Math.Abs(detJ) <= 1e-9)
            return null;

        var dx = clientX - p0x;
        var dy = clientY - p0y;
        var dgx = (dx * j22 - j12 * dy) / detJ;
        var dgy = (j11 * dy - dx * j21) / detJ;
        if (!double.IsFinite(dgx) || !double.IsFinite(dgy))
            return null;

        return (playerGridX + dgx, playerGridY + dgy);
    }

    private static bool TryProjectGridContinuous(
        double gx,
        double gy,
        double wz,
        float[] m,
        int windowWidth,
        int windowHeight,
        out double clientX,
        out double clientY)
    {
        var wx = gx * GridToWorld;
        var wy = gy * GridToWorld;
        var cw = wx * m[3] + wy * m[7] + wz * m[11] + m[15];
        if (!(cw > 0.001) || !double.IsFinite(cw))
        {
            clientX = 0;
            clientY = 0;
            return false;
        }

        var cx = wx * m[0] + wy * m[4] + wz * m[8] + m[12];
        var cy = wx * m[1] + wy * m[5] + wz * m[9] + m[13];
        if (!double.IsFinite(cx) || !double.IsFinite(cy))
        {
            clientX = 0;
            clientY = 0;
            return false;
        }

        clientX = (cx / cw / 2.0 + 0.5) * windowWidth;
        clientY = (0.5 - cy / cw / 2.0) * windowHeight;
        return true;
    }
}
