using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Traces the outline of the solid pixels in one strip of the terrain mask, for the terrain's
/// PolygonCollider2D strips.
///
/// Unity's own sprite outline (Sprite.GetPhysicsShape) smooths the shape a lot, so the collider can
/// sit a pixel or more off the visible ground and cut corners off small bumps and dips. This follows
/// the exact pixel edges instead, then removes the pixel staircase with a light simplify
/// (tolerancePx), so the ground you walk on is within a fraction of a pixel of the ground you see,
/// while slopes stay smooth to walk on.
///
/// Outer shapes come out counter-clockwise and holes (caves) clockwise, one path each, the same way
/// GetPhysicsShape returned them.
/// </summary>
public static class TerrainOutline
{
    // Directions of a step along a pixel edge.
    private const int Right = 0, Up = 1, Left = 2, Down = 3;
    private static readonly int[] StepX = { 1, 0, -1, 0 };
    private static readonly int[] StepY = { 0, 1, 0, -1 };

    // Reused between calls (the strips are rebuilt one at a time on the main thread).
    private static int[] firstOut = new int[0];
    private static int[] secondOut = new int[0];
    private static bool[] solid = new bool[0];
    private static readonly List<Vector2Int> loop = new List<Vector2Int>();
    private static readonly List<Vector2Int> corners = new List<Vector2Int>();
    private static readonly Stack<Vector2Int> ranges = new Stack<Vector2Int>();

    /// <summary>
    /// Traces columns [x0, x0 + width) of a mask that is mapWidth pixels wide and height tall
    /// (alpha > 0 = solid). Each path is added to paths in strip pixel coordinates: (0,0) is the
    /// bottom-left corner of the strip's first pixel. Returns how many paths were added.
    /// </summary>
    public static int Trace(Color32[] mask, int mapWidth, int x0, int width, int height, float tolerancePx, List<List<Vector2>> paths)
    {
        int vw = width + 1;
        int vertexCount = vw * (height + 1);
        if (firstOut.Length < vertexCount)
        {
            firstOut = new int[vertexCount];
            secondOut = new int[vertexCount];
        }
        for (int i = 0; i < vertexCount; i++) firstOut[i] = secondOut[i] = -1;

        // Copy the strip, and fill one pixel of every checkerboard 2x2 (two solid pixels touching only
        // at a corner): such a corner would pinch an outline into a figure eight, which colliders
        // handle badly. It moves the collider by at most one pixel there.
        int cells = width * height;
        if (solid.Length < cells) solid = new bool[cells];
        for (int y = 0; y < height; y++)
        {
            int row = y * mapWidth + x0;
            for (int x = 0; x < width; x++) solid[y * width + x] = mask[row + x].a != 0;
        }

        for (int pass = 0; pass < 4; pass++)
        {
            bool changed = false;
            for (int y = 0; y < height - 1; y++)
            {
                for (int x = 0; x < width - 1; x++)
                {
                    int i = y * width + x;
                    bool a = solid[i], b = solid[i + 1], c = solid[i + width], d = solid[i + width + 1];
                    if (a == d && b == c && a != b)
                    {
                        if (!a) solid[i] = true; else solid[i + 1] = true;
                        changed = true;
                    }
                }
            }
            if (!changed) break;
        }

        // Every edge between a solid pixel and an empty one (or the strip's border), pointing so the
        // solid pixel is on its left.
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                if (!solid[i]) continue;

                if (y == 0 || !solid[i - width]) AddEdge(x, y, Right, vw);
                if (x == width - 1 || !solid[i + 1]) AddEdge(x + 1, y, Up, vw);
                if (y == height - 1 || !solid[i + width]) AddEdge(x + 1, y + 1, Left, vw);
                if (x == 0 || !solid[i - 1]) AddEdge(x, y + 1, Down, vw);
            }
        }

        // Loops are started on plain corners first (one edge leaving), so a loop never starts on a
        // saddle corner, where it could not tell which way it is meant to close.
        int added = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int start = 0; start < vertexCount; start++)
            {
                if (pass == 0 && secondOut[start] >= 0) continue;
                while (firstOut[start] >= 0 || secondOut[start] >= 0)
                {
                    if (pass == 0 && secondOut[start] >= 0) break;
                    FollowLoop(start, vw);
                    if (Simplify(tolerancePx, out List<Vector2> path))
                    {
                        paths.Add(path);
                        added++;
                    }
                }
            }
        }

        return added;
    }

    private static void AddEdge(int vx, int vy, int direction, int vw)
    {
        int key = vy * vw + vx;
        if (firstOut[key] < 0) firstOut[key] = direction;
        else secondOut[key] = direction;
    }

    /// <summary>Walks one closed loop of edges from a corner, using the edges up as it goes.</summary>
    private static void FollowLoop(int startKey, int vw)
    {
        loop.Clear();
        int x = startKey % vw;
        int y = startKey / vw;
        int incoming = -1;

        while (true)
        {
            int key = y * vw + x;
            if (key == startKey && loop.Count > 0) break;   // closed
            int direction = TakeEdge(key, incoming);
            if (direction < 0) break;   // back at the start (every edge here is used)

            loop.Add(new Vector2Int(x, y));
            x += StepX[direction];
            y += StepY[direction];
            incoming = direction;
        }
    }

    /// <summary>
    /// Takes an unused edge leaving this corner. Where two leave it (two solid pixels touching only
    /// at the corner), the one turning left is taken (back around the same pixel), so diagonal neighbours stay separate shapes.
    /// </summary>
    private static int TakeEdge(int key, int incoming)
    {
        int a = firstOut[key];
        int b = secondOut[key];
        int pick;

        if (a >= 0 && b >= 0 && incoming >= 0)
            pick = a == (incoming + 1) % 4 ? a : b == (incoming + 1) % 4 ? b : a;
        else
            pick = a >= 0 ? a : b;

        if (pick < 0) return -1;
        if (pick == a) { firstOut[key] = b; secondOut[key] = -1; }
        else secondOut[key] = -1;
        return pick;
    }

    /// <summary>
    /// Keeps only the corners of the loop, then drops every corner closer than tolerancePx to the
    /// line between its neighbours (Douglas-Peucker, closed loop). False if too little is left.
    /// </summary>
    private static bool Simplify(float tolerancePx, out List<Vector2> path)
    {
        path = null;
        int n = loop.Count;
        if (n < 3) return false;

        corners.Clear();
        for (int i = 0; i < n; i++)
        {
            Vector2Int prev = loop[(i - 1 + n) % n];
            Vector2Int here = loop[i];
            Vector2Int next = loop[(i + 1) % n];
            if ((here - prev) != (next - here)) corners.Add(here);
        }

        int m = corners.Count;
        if (m < 3) return false;

        bool[] keep = new bool[m];

        // Split the loop at its first corner and the corner farthest from it, then simplify both halves.
        int far = 0;
        float best = -1f;
        for (int i = 1; i < m; i++)
        {
            float d = (corners[i] - corners[0]).sqrMagnitude;
            if (d > best) { best = d; far = i; }
        }

        keep[0] = keep[far] = true;
        float tolSq = tolerancePx * tolerancePx;
        ranges.Clear();
        ranges.Push(new Vector2Int(0, far));
        ranges.Push(new Vector2Int(far, m));   // m stands for corner 0 again

        while (ranges.Count > 0)
        {
            Vector2Int r = ranges.Pop();
            if (r.y - r.x < 2) continue;

            Vector2 a = corners[r.x];
            Vector2 b = corners[r.y % m];
            int worst = -1;
            float worstSq = tolSq;
            for (int i = r.x + 1; i < r.y; i++)
            {
                float d = DistanceSq(corners[i], a, b);
                if (d > worstSq) { worstSq = d; worst = i; }
            }

            if (worst < 0) continue;
            keep[worst] = true;
            ranges.Push(new Vector2Int(r.x, worst));
            ranges.Push(new Vector2Int(worst, r.y));
        }

        path = new List<Vector2>();
        for (int i = 0; i < m; i++)
            if (keep[i]) path.Add(corners[i]);

        return path.Count >= 3;
    }

    private static float DistanceSq(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lengthSq = ab.sqrMagnitude;
        if (lengthSq < 0.0001f) return (p - a).sqrMagnitude;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq);
        return (p - (a + ab * t)).sqrMagnitude;
    }
}
