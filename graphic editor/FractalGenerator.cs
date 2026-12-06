using System.Numerics;

namespace graphic_editor;

internal readonly record struct TerrainFace(Vector3 A, Vector3 B, Vector3 C);
internal readonly record struct Branch(Vector2 Start, Vector2 End, float Width);

internal static class FractalGenerator
{
    public const int FaceLimit = 65536;

    public static List<TerrainFace> Terrain(List<TerrainFace> outline, int steps, float low, float high, Random random)
    {
        if (outline.Count * Math.Pow(4, steps) > FaceLimit)
            throw new ArgumentException($"Слишком много граней. Уменьшите число итераций или исходных треугольников (предел {FaceLimit}).");

        var corners = new Dictionary<Vector3, Vector3>();
        Vector3 Lift(Vector3 p)
        {
            if (!corners.TryGetValue(p, out var lifted))
                corners[p] = lifted = new Vector3(p.X, p.Y, low + random.NextSingle() * (high - low));
            return lifted;
        }

        var faces = outline.Select(t => new TerrainFace(Lift(t.A), Lift(t.B), Lift(t.C))).ToList();
        for (int level = 0; level < steps; level++)
        {
            var next = new List<TerrainFace>(faces.Count * 4);
            var shared = new Dictionary<(Vector3, Vector3), Vector3>();
            float amplitude = (high - low) / (2 << level);
            Vector3 Mid(Vector3 a, Vector3 b)
            {
                var key = a.X < b.X || (a.X == b.X && a.Y < b.Y) ? (a,b) : (b,a);
                if (shared.TryGetValue(key, out var value)) return value;
                var mid = (a+b)/2;
                mid.Z = Math.Clamp(mid.Z + (2*random.NextSingle()-1)*amplitude, low, high);
                return shared[key] = mid;
            }
            foreach (var t in faces)
            {
                var ab=Mid(t.A,t.B); var bc=Mid(t.B,t.C); var ca=Mid(t.C,t.A);
                next.Add(new(t.A,ab,ca)); next.Add(new(ab,t.B,bc));
                next.Add(new(ca,bc,t.C)); next.Add(new(ab,bc,ca));
            }
            faces=next;
        }
        return faces.OrderBy(t=>t.A.Y+t.B.Y+t.C.Y).ToList();
    }

    public static List<Branch> Tree(Vector2 root, Vector2 tip, int steps, float low, float high, Random random)
    {
        var branches = new List<Branch>();
        void Grow(Vector2 a, Vector2 b, int remaining, float width)
        {
            branches.Add(new(a,b,width));
            if (remaining == 0) return;
            foreach (var sign in new[]{-1,1})
            {
                float angle = sign*(low + random.NextSingle()*(high-low))*MathF.PI/180;
                var direction=Vector2.Transform(b-a, Matrix3x2.CreateRotation(angle)) * 0.72f;
                Grow(b,b+direction,remaining-1,Math.Max(1,width*0.72f));
            }
        }
        Grow(root,tip,steps,Math.Clamp(Vector2.Distance(root,tip)/12,2,14));
        return branches;
    }
}
