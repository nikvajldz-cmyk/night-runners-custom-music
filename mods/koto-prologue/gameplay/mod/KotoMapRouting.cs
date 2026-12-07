using System;
using System.Collections.Generic;

internal sealed class KotoMapRoute
{
    internal KotoMapRoute(KotoMapPoint[] points, KotoMapPoint destination, float distanceMeters)
    {
        Points = points;
        Destination = destination;
        DistanceMeters = distanceMeters;
    }

    internal KotoMapPoint[] Points { get; }
    internal KotoMapPoint Destination { get; }
    internal float DistanceMeters { get; }
}

/// <summary>Routes along original traffic lanes in the local Koto coordinate system.</summary>
internal sealed class KotoMapRouting
{
    private const int AnchorCount = 6;
    private const float PlayerSnapRadius = 34f;
    private const float MarkerSnapRadius = 42f;
    private const float MapClickSnapRadius = 88f;
    private const float VerticalWindow = 4f;
    private const float MaxLinkLength = 26f;
    private readonly Lane[] lanes;

    private sealed class Lane
    {
        internal KotoMapPoint[] Points;
        internal float[] Distances;
        internal float Length;
        internal Edge[] Edges = Array.Empty<Edge>();
    }

    private readonly struct Edge
    {
        internal readonly int Target;
        internal readonly KotoMapPoint FirstControl;
        internal readonly KotoMapPoint SecondControl;
        internal readonly float Length;

        internal Edge(int target, KotoMapPoint first, KotoMapPoint second, float length)
        {
            Target = target;
            FirstControl = first;
            SecondControl = second;
            Length = length;
        }
    }

    private readonly struct Anchor
    {
        internal readonly int Lane;
        internal readonly float Along;
        internal readonly KotoMapPoint Point;
        internal readonly float Error;

        internal Anchor(int lane, float along, KotoMapPoint point, float error)
        {
            Lane = lane;
            Along = along;
            Point = point;
            Error = error;
        }
    }

    private KotoMapRouting(Lane[] lanes) => this.lanes = lanes;

    internal static KotoMapRouting Create(KotoMapData data)
    {
        var roads = data?.Roads;
        if (roads == null || roads.Length == 0) return new KotoMapRouting(Array.Empty<Lane>());
        var lanes = new Lane[roads.Length];
        var keys = new Dictionary<int, int>(roads.Length);
        for (int i = 0; i < roads.Length; i++)
        {
            var road = roads[i];
            var points = new List<KotoMapPoint>(road.Points.Length);
            foreach (var point in road.Points)
                if (points.Count == 0 || DistanceSquared(points[^1], point) > .04f)
                    points.Add(point);
            if (points.Count < 2) continue;

            var lengths = new float[points.Count];
            for (int segment = 1; segment < points.Count; segment++)
                lengths[segment] = lengths[segment - 1] + Distance(points[segment - 1], points[segment]);
            lanes[i] = new Lane { Points = points.ToArray(), Distances = lengths, Length = lengths[^1] };
            keys.Add(road.Id, i);
        }

        for (int i = 0; i < roads.Length; i++)
        {
            var lane = lanes[i];
            if (lane == null) continue;
            var edges = new List<Edge>();
            foreach (var next in roads[i].Links)
                if (keys.TryGetValue(next, out var id) && id != i && TryLink(lane, lanes[id], id, out var edge))
                    edges.Add(edge);
            lane.Edges = edges.ToArray();
        }
        return new KotoMapRouting(lanes);
    }

    internal bool TryBuild(KotoMapPoint player, KotoMapPoint selected, out KotoMapRoute route) =>
        TryBuild(player, default, selected, out route);

    internal bool TryBuild(KotoMapPoint player, KotoMapPoint direction, KotoMapPoint selected, out KotoMapRoute route)
    {
        route = null;
        if (!IsFinite(player) || !HasHorizontalCoordinates(selected)) return false;
        var starts = Nearest(player, PlayerSnapRadius, direction);
        var ends = Nearest(selected, float.IsFinite(selected.Y) ? MarkerSnapRadius : MapClickSnapRadius, default);
        if (starts.Count == 0 || ends.Count == 0) return false;

        // Do not cross several lanes or change deck just because that lane happens to reach the waypoint.
        var from = starts[0];
        var distances = new float[lanes.Length];
        var parents = new int[lanes.Length];
        var connections = new Edge[lanes.Length];
        Array.Fill(distances, float.PositiveInfinity);
        Array.Fill(parents, -2);
        var queue = new PriorityQueue<int, float>();
        foreach (var edge in lanes[from.Lane].Edges)
            Visit(edge, lanes[from.Lane].Length - from.Along, -1, distances, parents, connections, queue);
        while (queue.TryDequeue(out int lane, out float meters))
        {
            if (meters != distances[lane]) continue;
            foreach (var edge in lanes[lane].Edges)
                Visit(edge, meters + lanes[lane].Length, lane, distances, parents, connections, queue);
        }

        var chosen = default(Anchor);
        var chosenDistance = float.PositiveInfinity;
        var score = float.PositiveInfinity;
        bool direct = false;
        float anchorTolerance = float.IsFinite(selected.Y) ? 5f : 9f;
        foreach (var end in ends)
        {
            if (end.Error > ends[0].Error + anchorTolerance) break;
            bool forward = from.Lane == end.Lane && end.Along >= from.Along;
            var length = forward ? end.Along - from.Along : distances[end.Lane] + end.Along;
            if (!float.IsFinite(length)) continue;
            var match = end.Error + Math.Min(6f, length / 1200f);
            if (match >= score) continue;
            score = match;
            chosen = end;
            chosenDistance = length;
            direct = forward;
        }
        if (!float.IsFinite(chosenDistance)) return false;

        var points = new List<KotoMapPoint>();
        AddPoint(points, from.Point);
        if (direct)
        {
            AddLanePart(points, lanes[from.Lane], from.Along, chosen.Along);
        }
        else
        {
            var chain = new List<int>();
            for (int lane = chosen.Lane; lane >= 0; lane = parents[lane]) chain.Add(lane);
            chain.Reverse();
            var current = lanes[from.Lane];
            AddLanePart(points, current, from.Along, current.Length + .05f);
            foreach (int lane in chain)
            {
                var next = lanes[lane];
                AddLink(points, current.Points[^1], connections[lane], next.Points[0]);
                AddLanePart(points, next, 0f, lane == chosen.Lane ? chosen.Along : next.Length + .05f);
                current = next;
            }
        }
        AddPoint(points, chosen.Point);
        route = new KotoMapRoute(points.ToArray(), chosen.Point, chosenDistance);
        return true;
    }

    internal bool TrySnapDestination(KotoMapPoint player, KotoMapPoint selected, out KotoMapPoint destination)
    {
        destination = default;
        if (!HasHorizontalCoordinates(selected)) return false;
        var ends = Nearest(selected, float.IsFinite(selected.Y) ? MarkerSnapRadius : MapClickSnapRadius, default);
        if (ends.Count == 0) return false;
        destination = ends[0].Point;
        if (float.IsFinite(selected.Y) || !float.IsFinite(player.Y)) return true;

        // A click provides no height. If roads overlap on the map, prefer the player's deck for an unrouted pin.
        var near = ends[0].Error + 2f;
        foreach (var anchor in ends)
        {
            if (anchor.Error > near) break;
            if (Math.Abs(anchor.Point.Y - player.Y) < Math.Abs(destination.Y - player.Y)) destination = anchor.Point;
        }
        return true;
    }

    private List<Anchor> Nearest(KotoMapPoint point, float radius, KotoMapPoint heading)
    {
        var result = new List<Anchor>(AnchorCount + 1);
        var hasHeight = float.IsFinite(point.Y);
        var aim = Unit(new KotoMapPoint(heading.X, 0f, heading.Z));
        var filterDirection = aim.X != 0f || aim.Z != 0f;
        float range = radius * radius;
        for (int laneIndex = 0; laneIndex < lanes.Length; laneIndex++)
        {
            var lane = lanes[laneIndex];
            if (lane == null) continue;
            var closest = default(Anchor);
            float best = float.PositiveInfinity;
            for (int i = 1; i < lane.Points.Length; i++)
            {
                var a = lane.Points[i - 1];
                var b = lane.Points[i];
                var edge = Subtract(b, a);
                float horizontal = edge.X * edge.X + edge.Z * edge.Z;
                if (horizontal <= .001f || (filterDirection && Dot(aim, edge) < MathF.Sqrt(horizontal) * .05f)) continue;
                float t = Math.Clamp(((point.X - a.X) * edge.X + (point.Z - a.Z) * edge.Z) / horizontal, 0f, 1f);
                var projected = Add(a, Scale(edge, t));
                float dx = projected.X - point.X;
                float dz = projected.Z - point.Z;
                float planar = dx * dx + dz * dz;
                if (planar > range) continue;
                float elevation = hasHeight ? Math.Abs(projected.Y - point.Y) : 0f;
                if (elevation > VerticalWindow) continue;
                float error = planar + elevation * elevation * 5f;
                if (error >= best) continue;
                best = error;
                var along = lane.Distances[i - 1] + (lane.Distances[i] - lane.Distances[i - 1]) * t;
                closest = new Anchor(laneIndex, along, projected, MathF.Sqrt(error));
            }
            if (!float.IsFinite(best)) continue;
            int insert = result.FindIndex(other => closest.Error < other.Error);
            if (insert < 0) insert = result.Count;
            if (insert >= AnchorCount) continue;
            result.Insert(insert, closest);
            if (result.Count > AnchorCount) result.RemoveAt(AnchorCount);
        }
        return result;
    }

    private static void Visit(Edge edge, float traveled, int from, float[] distances, int[] parents, Edge[] connections,
        PriorityQueue<int, float> queue)
    {
        float meters = traveled + edge.Length;
        if (meters >= distances[edge.Target]) return;
        distances[edge.Target] = meters;
        parents[edge.Target] = from;
        connections[edge.Target] = edge;
        queue.Enqueue(edge.Target, meters);
    }

    // The native traffic adapter uses these same conditions for the 178 donor transitions verified against road collision.
    private static bool TryLink(Lane from, Lane to, int id, out Edge edge)
    {
        edge = default;
        var a = from.Points[^1];
        var b = to.Points[0];
        var delta = Subtract(b, a);
        float gap = Distance(a, b);
        if (gap < .5f || gap > MaxLinkLength || Math.Abs(delta.Y) > gap * .13f) return false;
        var tail = Unit(Subtract(a, from.Points[^2]));
        var lead = Unit(Subtract(to.Points[1], b));
        var gapDirection = Scale(delta, 1f / gap);
        if (Dot(tail, gapDirection) < .8f || Dot(lead, gapDirection) < .8f || Dot(tail, lead) < .78f) return false;
        var first = Add(a, Scale(tail, gap / 3f));
        var second = Subtract(b, Scale(lead, gap / 3f));
        edge = new Edge(id, first, second, Distance(a, first) + Distance(first, second) + Distance(second, b));
        return true;
    }

    private static void AddLanePart(List<KotoMapPoint> result, Lane lane, float start, float end)
    {
        for (int i = 0; i < lane.Distances.Length; i++)
            if (lane.Distances[i] > start && lane.Distances[i] < end)
                AddPoint(result, lane.Points[i]);
    }

    private static void AddLink(List<KotoMapPoint> result, KotoMapPoint start, Edge edge, KotoMapPoint end)
    {
        AddPoint(result, start);
        AddPoint(result, edge.FirstControl);
        AddPoint(result, edge.SecondControl);
        AddPoint(result, end);
    }

    private static void AddPoint(List<KotoMapPoint> points, KotoMapPoint point)
    {
        if (points.Count == 0 || DistanceSquared(points[^1], point) > .0025f) points.Add(point);
    }

    private static bool IsFinite(KotoMapPoint point) => HasHorizontalCoordinates(point) && float.IsFinite(point.Y);
    private static bool HasHorizontalCoordinates(KotoMapPoint point) => float.IsFinite(point.X) && float.IsFinite(point.Z);
    private static KotoMapPoint Add(KotoMapPoint a, KotoMapPoint b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    private static KotoMapPoint Subtract(KotoMapPoint a, KotoMapPoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    private static KotoMapPoint Scale(KotoMapPoint point, float by) => new(point.X * by, point.Y * by, point.Z * by);
    private static float Dot(KotoMapPoint a, KotoMapPoint b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static float DistanceSquared(KotoMapPoint a, KotoMapPoint b) => Dot(Subtract(a, b), Subtract(a, b));
    private static float Distance(KotoMapPoint a, KotoMapPoint b) => MathF.Sqrt(DistanceSquared(a, b));

    private static KotoMapPoint Unit(KotoMapPoint direction)
    {
        float square = Dot(direction, direction);
        return float.IsFinite(square) && square > .0001f ? Scale(direction, 1f / MathF.Sqrt(square)) : default;
    }
}
