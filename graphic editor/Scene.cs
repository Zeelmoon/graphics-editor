using System.Numerics;
using System.Drawing.Drawing2D;

namespace graphic_editor;

internal enum Kind { Point, Edge, Triangle, Group }

internal sealed class Shape
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Kind Kind { get; set; }
    public string Name { get; set; } = "";
    public Guid? Parent { get; set; }
    public Guid[] Links { get; set; } = [];
    public float X { get; set; }
    public float Y { get; set; }
    public int Ink { get; set; } = Color.MidnightBlue.ToArgb();
    public DashStyle Style { get; set; }
    public bool SmoothContour { get; set; }
}

internal sealed class Scene
{
    public List<Shape> Items { get; set; } = [];
    public Shape Get(Guid id) => Items.First(x => x.Id == id);
    public Shape Add(Kind kind, params Guid[] links)
    {
        var item = new Shape { Kind = kind, Links = links, Name = (kind switch {
            Kind.Point => "Точка", Kind.Edge => "Отрезок", Kind.Triangle => "Треугольник", _ => "Группа"
        }) + " " + (Items.Count + 1) };
        Items.Add(item);
        return item;
    }
    public Shape Point(float x, float y)
    {
        var p = Add(Kind.Point);
        p.X = x;
        p.Y = y;
        return p;
    }
    public Shape Edge(Guid a, Guid b) => Items.FirstOrDefault(x => x.Kind == Kind.Edge && x.Links.Contains(a) && x.Links.Contains(b)) ?? Add(Kind.Edge, a, b);
    public IEnumerable<Shape> Points(Shape item) => item.Kind switch {
        Kind.Point => [item],
        Kind.Group => Items.Where(x => x.Parent == item.Id).SelectMany(Points).Distinct(),
        _ => item.Links.Select(Get)
    };
    public static Vector2 Pos(Shape p) => new(p.X, p.Y);
    public static bool Valid(Vector2 a, Vector2 b, Vector2 c) =>
        Math.Abs((b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X)) > 0.0001f;
    public void Delete(Shape item)
    {
        var removed = new HashSet<Guid> { item.Id };
        bool changed;
        do {
            changed = false;
            foreach (var x in Items)
                if ((x.Parent is Guid parent && removed.Contains(parent)) || x.Links.Any(removed.Contains))
                    changed |= removed.Add(x.Id);
        } while (changed);
        Items.RemoveAll(x => removed.Contains(x.Id));
    }
    public static Vector2 Foot(Vector2 a, Vector2 b, Vector2 c, int mode)
    {
        var side = c-b;
        return mode switch {
            0 => b + side * (Vector2.Dot(a-b,side)/side.LengthSquared()),
            1 => (b+c)/2,
            _ => b + side * (Vector2.Distance(a,b)/(Vector2.Distance(a,b)+Vector2.Distance(a,c)))
        };
    }
}
