namespace graphic_editor;

internal sealed record SplineChain(Guid[] Vertices, bool Closed, Shape[] Edges)
{
    public static List<SplineChain> FromEdges(IEnumerable<Shape> edges)
    {
        var adjacent = new Dictionary<Guid, List<Shape>>();
        foreach (var edge in edges)
        {
            if (edge.Links[0] == edge.Links[1])
                continue;

            foreach (var vertex in edge.Links)
            {
                if (!adjacent.TryGetValue(vertex, out var incident))
                    adjacent.Add(vertex, incident = []);
                incident.Add(edge);
            }
        }

        var visited = new HashSet<Guid>();
        var chains = new List<SplineChain>();

        void Walk(Guid start, Shape first)
        {
            var vertices = new List<Guid> { start };
            var chainEdges = new List<Shape>();
            var edge = first;
            var current = start;
            bool closed = false;
            while (visited.Add(edge.Id))
            {
                chainEdges.Add(edge);
                current = edge.Links[0] == current ? edge.Links[1] : edge.Links[0];
                if (current == start && adjacent[start].Count == 2)
                {
                    closed = true;
                    break;
                }

                vertices.Add(current);
                var incident = adjacent[current];
                if (incident.Count != 2)
                    break;
                edge = incident[0] == edge ? incident[1] : incident[0];
            }

            if (vertices.Count >= 3 && vertices.Distinct().Count() >= 3)
                chains.Add(new SplineChain(vertices.ToArray(), closed, chainEdges.ToArray()));
        }

        // Trace open chains between endpoints or junctions, then the remaining cycles.
        foreach (var (vertex, incident) in adjacent)
            if (incident.Count != 2)
                foreach (var edge in incident)
                    Walk(vertex, edge);

        foreach (var (vertex, incident) in adjacent)
            foreach (var edge in incident)
                Walk(vertex, edge);

        return chains;
    }
}
