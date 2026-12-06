using System.Numerics;
using System.Drawing.Drawing2D;
using System.Text.Json;

namespace graphic_editor;

internal sealed class GeometryForm : Form
{
    private sealed class Surface : Panel { public Surface() { DoubleBuffered = true; BackColor = Color.White; } }
    private Scene scene = new();
    private readonly Surface paper = new() { Dock = DockStyle.Fill };
    private readonly TreeView layers = new() { Dock = DockStyle.Left, Width = 205, CheckBoxes = true, HideSelection = false };
    private readonly FlowLayoutPanel props = new() { Dock = DockStyle.Right, Width = 228, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8) };
    private readonly ToolStripStatusLabel status = new();
    private readonly List<Guid> pending = [];
    private int mode;
    private float zoom = 1;
    private Vector2 offset;
    private Point? pan;
    private readonly ToolStripDropDownButton scale = new("100%");
    private readonly ComboBox style = Choice("Сплошная", "Штрих", "Точки");
    private readonly CheckBox smoothContour = new() { Text = "Кубический сплайн", AutoSize = true };
    private readonly ComboBox vertex = Choice("A", "B", "C");
    private readonly ComboBox measure = Choice("Высота", "Медиана", "Биссектриса");
    private readonly NumericUpDown[] coords = new NumericUpDown[6];
    private readonly NumericUpDown[] trs = new NumericUpDown[6];
    private readonly Label result = new() { AutoSize = true };
    private Shape? selected;
    private Point? drag;
    private Point? pointer;
    private bool dirty;

    public GeometryForm()
    {
        Text = "Геометрия";
        ClientSize = new Size(1160, 800);
        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        void Action(string name, Action click) => bar.Items.Add(name, null, (_,_) => click());
        Action("Открыть", Open);
        Action("Сохранить", () => Save());
        bar.Items.Add(new ToolStripSeparator());
        var palette = new FlowLayoutPanel { AutoSize=true, WrapContents=false, BackColor=Color.FromArgb(38,42,55), Padding=new Padding(5) };
        string[] namesOfTools = ["Выбор", "Точка", "Отрезок", "Симплекс"];
        string[] symbols = ["↖", "●", "╱", "△"];
        var tips = new ToolTip();
        Disposed += (_,_) => tips.Dispose();
        for (int i=0; i<symbols.Length; i++) {
            int index=i;
            var button=new Button { Text=symbols[i], AccessibleName=namesOfTools[i], Width=44, Height=37,
                FlatStyle=FlatStyle.Flat, ForeColor=Color.White, TabStop=true, Margin=new Padding(2),
                BackColor=i==0 ? Color.RoyalBlue : palette.BackColor };
            button.FlatAppearance.BorderSize=0;
            tips.SetToolTip(button,namesOfTools[i]);
            button.Click += (_,_) => {
                mode=index;
                pending.Clear();
                foreach(Control other in palette.Controls) other.BackColor=other==button ? Color.RoyalBlue : palette.BackColor;
                paper.Cursor=mode==0 ? Cursors.Default : Cursors.Cross;
                paper.Focus();
                UpdateSelection();
            };
            palette.Controls.Add(button);
        }
        paper.Controls.Add(palette);
        void PlacePalette() => palette.Location=new Point(Math.Max(0,(paper.Width-palette.Width)/2),Math.Max(0,paper.Height-palette.Height-16));
        paper.Resize += (_,_)=>PlacePalette();
        Shown += (_,_)=>PlacePalette();
        scale.Alignment=ToolStripItemAlignment.Right;
        scale.ToolTipText="Масштаб просмотра";
        foreach(int percent in new[]{10,25,50,75,100,150,200,400,800})
            scale.DropDownItems.Add($"{percent}%",null,(_,_)=>SetZoom(percent/100f,new Point(paper.Width/2,paper.Height/2)));
        bar.Items.Add(scale);
        props.BackColor=Color.WhiteSmoke;
        layers.BorderStyle=BorderStyle.None;
        Action("Сгруппировать отмеченные", Group);
        Action("Разгруппировать", Ungroup);
        Action("Удалить", () => { if (selected != null) { scene.Delete(selected); RefreshScene(null); } });
        var bottom = new StatusStrip();
        bottom.Items.Add(status);
        var pages = new TabControl { Dock = DockStyle.Fill };
        var geometry = new TabPage("Геометрия");
        geometry.Controls.Add(paper); geometry.Controls.Add(props); geometry.Controls.Add(layers);
        geometry.Controls.Add(bottom); geometry.Controls.Add(bar);
        var fractals = new TabPage("Фракталы");
        fractals.Controls.Add(new FractalPage { Dock = DockStyle.Fill });
        pages.TabPages.Add(geometry);
        pages.TabPages.Add(fractals);
        var threeD = new TabPage("3D");
        threeD.Controls.Add(new ThreeDPage { Dock = DockStyle.Fill });
        pages.TabPages.Add(threeD);
        Controls.Add(pages);
        ConfigureGroupRenaming();
        layers.AfterSelect += (_,e) => { selected = e.Node?.Tag as Shape; UpdateSelection(); };
        paper.MouseWheel += (_,e)=>SetZoom(zoom*MathF.Pow(1.25f,e.Delta/120f),e.Location);
        paper.Paint += (_,e) => PaintScene(e.Graphics);
        paper.MouseDown += Down;
        paper.MouseUp += (_,_) => { drag = pan = null; paper.Capture = false; };
        paper.MouseCaptureChanged += (_,_) => drag = pan = null;
        paper.MouseMove += (_,e) => {
            if (pan is Point origin) {
                offset += new Vector2(e.X-origin.X,e.Y-origin.Y);
                pan=e.Location;
                paper.Invalidate();
            }
            pointer = e.Location;
            UpdateStatus();
            if (drag is Point prev && selected != null) {
                Transform(Matrix3x2.CreateTranslation((e.X-prev.X)/zoom,(e.Y-prev.Y)/zoom));
                drag = e.Location;
            }
        };
        Label("Оформление объекта");
        props.Controls.Add(style);
        Button("Применить стиль", () => { if (selected != null) { selected.Style = (DashStyle)style.SelectedIndex; Changed(); } });
        Button("Цвет объекта…", () => {
            if (selected == null) return;
            using var d = new ColorDialog { Color = Color.FromArgb(selected.Ink) };
            if (d.ShowDialog(this)==DialogResult.OK) { selected.Ink=d.Color.ToArgb(); Changed(); }
        });
        props.Controls.Add(smoothContour);
        smoothContour.Click += (_, _) =>
        {
            if (selected is not { Kind: Kind.Triangle or Kind.Group } shape)
                return;

            shape.SmoothContour = smoothContour.Checked;
            Changed();
        };
        Label("Преобразование выделения");
        string[] names = ["Перенос X", "Перенос Y", "Угол, °", "Масштаб X", "Масштаб Y", "Ось проекции, °"];
        for (int i=0;i<6;i++) {
            Label(names[i]);
            var n = Number(i is 3 or 4 ? 1 : 0);
            trs[i]=n;
            var row = Row();
            var slider = new TrackBar { Width=98, Height=24, AutoSize=false, Minimum=-180, Maximum=180, TickStyle=TickStyle.None, Value=(int)n.Value };
            slider.Scroll += (_,_) => n.Value=slider.Value;
            n.ValueChanged += (_,_) => slider.Value=Math.Clamp((int)n.Value,-180,180);
            row.Controls.Add(slider); row.Controls.Add(n);
        }
        var mirror = Choice("Без отражения","Отразить по X","Отразить по Y");
        props.Controls.Add(mirror);
        var projection = new CheckBox { Text="Проецировать на ось", AutoSize=true };
        props.Controls.Add(projection);
        Button("Применить TRSMP", () => {
            if (selected == null) return;
            var pts=scene.Points(selected).ToArray();
            if (pts.Length==0) return;
            var center=pts.Select(Scene.Pos).Aggregate(Vector2.Zero,(a,b)=>a+b)/pts.Length;
            float V(int i)=>(float)trs[i].Value;
            var m=Matrix3x2.CreateTranslation(-center)*Matrix3x2.CreateScale(V(3),V(4))*Matrix3x2.CreateRotation(V(2)*MathF.PI/180)
                *Matrix3x2.CreateScale(mirror.SelectedIndex==2?-1:1,mirror.SelectedIndex==1?-1:1);
            if (projection.Checked) {
                var angle=V(5)*MathF.PI/180;
                m*=Matrix3x2.CreateRotation(-angle)*Matrix3x2.CreateScale(1,0)*Matrix3x2.CreateRotation(angle);
            }
            Transform(m*Matrix3x2.CreateTranslation(center+new Vector2(V(0),V(1))));
        });
        Label("Треугольник по координатам");
        int[] defaults=[60,60,220,80,100,200];
        for(int i=0;i<3;i++) {
            var row=Row(); row.Controls.Add(new Label { Text="ABC"[i].ToString(), Width=18 });
            for(int j=0;j<2;j++) { int k=i*2+j; coords[k]=Number(defaults[k]); row.Controls.Add(coords[k]); }
        }
        Button("Создать треугольник", CoordinateTriangle);
        Label("Измерение от вершины");
        var options=Row(); vertex.Width=48; measure.Width=120;
        options.Controls.Add(vertex); options.Controls.Add(measure); props.Controls.Add(result);
        vertex.SelectedIndexChanged += (_,_)=>UpdateSelection();
        measure.SelectedIndexChanged += (_,_)=>UpdateSelection();
        FormClosing += (_,e)=>e.Cancel=!AllowClose();
        UpdateSelection();
    }

    private static ComboBox Choice(params string[] values) {
        var c=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList }; c.Items.AddRange(values); c.SelectedIndex=0; return c;
    }
    private static NumericUpDown Number(int value)=>new() { Width=76, Minimum=-100000, Maximum=100000, DecimalPlaces=2, Value=value };
    private FlowLayoutPanel Row() { var row=new FlowLayoutPanel { AutoSize=true, WrapContents=false }; props.Controls.Add(row); return row; }
    private void Label(string s)=>props.Controls.Add(new Label { Text=s,AutoSize=true, Margin=new Padding(3,8,3,2) });
    private void Button(string s,Action action) { var b=new Button {Text=s,AutoSize=true}; b.Click+=(_,_)=>action(); props.Controls.Add(b); }
    private string Hint()=>mode switch { 1=>"Щёлкните на холсте",2=>$"Выберите точку {pending.Count+1} из 2",3=>$"Выберите отрезок {pending.Count+1} из 3",_=>"Перетащите объект для перемещения" };
    private Vector2 World(Point p) => (new Vector2(p.X,p.Y)-offset)/zoom;
    private void SetZoom(float factor, Point anchor) {
        var world=World(anchor);
        zoom=Math.Clamp(factor,0.1f,8f);
        offset=new Vector2(anchor.X,anchor.Y)-world*zoom;
        scale.Text=$"{zoom:P0}";
        UpdateStatus();
        paper.Invalidate();
    }
    private void UpdateStatus() => status.Text = pointer is Point p ? $"X {World(p).X:0.##}   Y {World(p).Y:0.##}    {Hint()}" : Hint();
    private void Changed() { dirty=true; UpdateSelection(); }
    private void Transform(Matrix3x2 m) {
        foreach(var p in scene.Points(selected!).Distinct()) { var v=Vector2.Transform(Scene.Pos(p),m); p.X=v.X; p.Y=v.Y; }
        Changed();
    }
    private void RefreshScene(Shape? target) {
        layers.BeginUpdate(); layers.Nodes.Clear();
        void AddNodes(TreeNodeCollection nodes, Guid? parent) {
            foreach(var x in scene.Items.Where(s=>s.Parent==parent)) {
                var node=nodes.Add(x.Name); node.Tag=x;
                if(x.Kind==Kind.Group) AddNodes(node.Nodes,x.Id);
                if(x==target) layers.SelectedNode=node;
            }
        }
        AddNodes(layers.Nodes,null); layers.ExpandAll(); layers.EndUpdate();
        selected=target; pending.Clear(); Changed();
    }
    private void ConfigureGroupRenaming()
    {
        layers.LabelEdit = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Переименовать группу", null, (_, _) =>
        {
            if (layers.SelectedNode?.Tag is Shape { Kind: Kind.Group })
                layers.SelectedNode.BeginEdit();
        });
        layers.Disposed += (_, _) => menu.Dispose();
        layers.NodeMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.Node.Tag is Shape { Kind: Kind.Group })
            {
                layers.SelectedNode = e.Node;
                menu.Show(layers, e.Location);
            }
        };
        layers.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F2 && layers.SelectedNode?.Tag is Shape { Kind: Kind.Group })
            {
                e.SuppressKeyPress = true;
                layers.SelectedNode.BeginEdit();
            }
        };
        layers.BeforeLabelEdit += (_, e) => e.CancelEdit = e.Node?.Tag is not Shape { Kind: Kind.Group };
        layers.AfterLabelEdit += (_, e) =>
        {
            if (e.Node?.Tag is not Shape { Kind: Kind.Group } group || string.IsNullOrWhiteSpace(e.Label))
            {
                e.CancelEdit = true;
                return;
            }

            if (group.Name != e.Label)
            {
                group.Name = e.Label;
                Changed();
            }
        };
    }

    private void Group() {
        var checkedItems=new List<Shape>();
        void Visit(TreeNode n) { if(n.Checked) checkedItems.Add((Shape)n.Tag!); else foreach(TreeNode child in n.Nodes) Visit(child); }
        foreach(TreeNode n in layers.Nodes) Visit(n);
        if(checkedItems.Count==0) return;
        var group=scene.Add(Kind.Group);
        group.Parent=checkedItems.All(x=>x.Parent==checkedItems[0].Parent)?checkedItems[0].Parent:null;
        foreach(var x in checkedItems) x.Parent=group.Id;
        RefreshScene(group);
    }
    private void Ungroup() {
        if(selected?.Kind!=Kind.Group) return;
        foreach(var x in scene.Items.Where(x=>x.Parent==selected.Id)) x.Parent=selected.Parent;
        scene.Items.Remove(selected); RefreshScene(null);
    }
    private void CoordinateTriangle() {
        Vector2 V(int i)=>new((float)coords[i].Value,(float)coords[i+1].Value);
        if(!Scene.Valid(V(0),V(2),V(4))) { MessageBox.Show(this,"Задайте три неколлинеарные вершины."); return; }
        var ids=new[]{V(0),V(2),V(4)}.Select(v=>scene.Point(v.X,v.Y).Id).ToArray();
        for(int i=0;i<3;i++) scene.Edge(ids[i],ids[(i+1)%3]);
        RefreshScene(scene.Add(Kind.Triangle,ids));
    }
    private void Down(object? sender, MouseEventArgs e) {
        paper.Focus();
        if(e.Button==MouseButtons.Middle) { pan=e.Location; paper.Capture=true; return; }
        if(e.Button!=MouseButtons.Left) return;
        pointer=e.Location;
        var v=World(e.Location);
        var hit=Hit(v,mode);
        if(mode==1) { RefreshScene(scene.Point(v.X,v.Y)); return; }
        if(mode==0) {
            if(hit!=null && selected?.Kind==Kind.Group && scene.Points(hit).All(scene.Points(selected).Contains)) hit=selected;
            SelectNode(hit); drag=hit==null?null:e.Location; paper.Capture=drag!=null; return;
        }
        if(hit==null || pending.Contains(hit.Id)) return;
        pending.Add(hit.Id);
        if(mode==2 && pending.Count==2) RefreshScene(scene.Edge(pending[0],pending[1]));
        else if(mode==3 && pending.Count==3) {
            var edges=pending.Select(scene.Get).ToArray();
            var ids=edges.SelectMany(x=>x.Links).Distinct().ToArray();
            if(ids.Length==3 && Scene.Valid(Scene.Pos(scene.Get(ids[0])),Scene.Pos(scene.Get(ids[1])),Scene.Pos(scene.Get(ids[2]))))
                RefreshScene(scene.Add(Kind.Triangle,ids));
            else { pending.Clear(); MessageBox.Show(this,"Три отрезка должны образовывать замкнутый невырожденный треугольник."); }
        }
        UpdateSelection();
    }
    private void SelectNode(Shape? x) {
        TreeNode? Find(TreeNodeCollection list) {
            foreach(TreeNode n in list) { if(n.Tag==x) return n; var hit=Find(n.Nodes); if(hit!=null)return hit; } return null;
        }
        layers.SelectedNode=Find(layers.Nodes); selected=x; UpdateSelection();
    }
    private Shape? Hit(Vector2 p,int mode) {
        HashSet<(Guid, Guid)> hiddenEdges = mode == 0 ? SmoothedSides() : [];
        var splines = mode == 0 ? GroupSplines().ToArray() : [];
        var splineEdges = splines.SelectMany(item => item.Chain.Edges).ToHashSet();
        foreach(var x in scene.Items.OrderBy(x=>x.Kind).ThenByDescending(x=>scene.Items.IndexOf(x))) {
            if(x.Kind==Kind.Group || (mode==2 && x.Kind!=Kind.Point) || (mode==3 && x.Kind!=Kind.Edge)) continue;
            var a=scene.Points(x).Select(Scene.Pos).ToArray();
            if(x.Kind==Kind.Point && Vector2.Distance(p,a[0])<=8/zoom) return x;
            if(x.Kind==Kind.Edge) {
                if (x != selected && (splineEdges.Contains(x) || hiddenEdges.Contains(Side(x.Links[0], x.Links[1])))) continue;
                var d=a[1]-a[0]; var t=Math.Clamp(Vector2.Dot(p-a[0],d)/Math.Max(0.000001f,d.LengthSquared()),0,1);
                if(Vector2.Distance(p,a[0]+t*d)<=6/zoom) return x;
            }
            if(x.Kind==Kind.Triangle) {
                using var path = TriangleContour(x, a);
                if(path.IsVisible(P(p))) return x;
            }
        }
        if (mode == 0)
        {
            using var hitPen = new Pen(Color.Black, 12 / zoom);
            foreach (var (group, chain) in splines.Reverse())
            {
                using var path = ChainContour(chain);
                if (path.IsOutlineVisible(P(p), hitPen))
                    return group;
            }
        }
        return null;
    }
    private static PointF P(Vector2 v)=>new(v.X,v.Y);

    private static bool UsesSpline(Shape triangle, Vector2[] vertices) =>
        triangle.SmoothContour && Scene.Valid(vertices[0], vertices[1], vertices[2]);

    private static GraphicsPath TriangleContour(Shape triangle, Vector2[] vertices)
    {
        var path = new GraphicsPath();
        var points = vertices.Select(P).ToArray();
        if (UsesSpline(triangle, vertices))
            path.AddClosedCurve(points, 0.5f);
        else
            path.AddPolygon(points);
        return path;
    }

    private static (Guid, Guid) Side(Guid a, Guid b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);

    private List<SplineChain> Chains(Shape group) =>
        SplineChain.FromEdges(scene.Items.Where(item => item.Parent == group.Id && item.Kind == Kind.Edge));

    private IEnumerable<(Shape Group, SplineChain Chain)> GroupSplines() =>
        scene.Items.Where(item => item.Kind == Kind.Group && item.SmoothContour)
            .SelectMany(group => Chains(group).Select(chain => (group, chain)));

    private GraphicsPath ChainContour(SplineChain chain)
    {
        var points = chain.Vertices.Select(id => P(Scene.Pos(scene.Get(id)))).ToArray();
        var path = new GraphicsPath();
        if (chain.Closed)
            path.AddClosedCurve(points, 0.5f);
        else
            path.AddCurve(points, 0.5f);
        return path;
    }

    private HashSet<(Guid, Guid)> SmoothedSides()
    {
        var smooth = new HashSet<(Guid, Guid)>();
        var straight = new HashSet<(Guid, Guid)>();
        foreach (var triangle in scene.Items.Where(item => item.Kind == Kind.Triangle))
        {
            var vertices = scene.Points(triangle).Select(Scene.Pos).ToArray();
            var sides = UsesSpline(triangle, vertices) ? smooth : straight;
            for (int i = 0; i < 3; i++)
                sides.Add(Side(triangle.Links[i], triangle.Links[(i + 1) % 3]));
        }
        smooth.ExceptWith(straight);
        return smooth;
    }
    private (Vector2 A,Vector2 Foot)? Measurement() {
        if(selected?.Kind!=Kind.Triangle) return null;
        var a=scene.Points(selected).Select(Scene.Pos).ToArray();
        if(!Scene.Valid(a[0],a[1],a[2])) return null;
        int i=vertex.SelectedIndex;
        return (a[i],Scene.Foot(a[i],a[(i+1)%3],a[(i+2)%3],measure.SelectedIndex));
    }
    private void UpdateSelection() {
        if(selected!=null) style.SelectedIndex=(int)selected.Style;
        smoothContour.Enabled = selected is { Kind: Kind.Triangle }
            || selected is { Kind: Kind.Group } group && (group.SmoothContour || Chains(group).Count > 0);
        smoothContour.Checked = selected is { Kind: Kind.Triangle or Kind.Group, SmoothContour: true };
        result.Text=Measurement() is {} m?$"{measure.Text} = {Vector2.Distance(m.A,m.Foot):0.##} пикс.":"Выберите треугольник";
        UpdateStatus(); paper.Invalidate();
    }
    private void PaintScene(Graphics g) {
        g.TranslateTransform(offset.X,offset.Y);
        g.ScaleTransform(zoom,zoom);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        HashSet<(Guid, Guid)> hiddenEdges = mode == 3 ? [] : SmoothedSides();
        var splines = GroupSplines().ToArray();
        var splineEdges = splines.SelectMany(item => item.Chain.Edges).ToHashSet();
        foreach(var x in scene.Items.OrderByDescending(x=>x.Kind)) {
            if(x.Kind==Kind.Group) continue;
            if (x.Kind == Kind.Edge && x != selected
                && (hiddenEdges.Contains(Side(x.Links[0], x.Links[1])) || mode != 3 && splineEdges.Contains(x))) continue;
            var vertices = scene.Points(x).Select(Scene.Pos).ToArray();
            var ink=Color.FromArgb(x.Ink);
            using var pen=new Pen(x==selected || pending.Contains(x.Id)?Color.DeepPink:ink,2){DashStyle=x.Style};
            using var brush=new SolidBrush(x.Kind==Kind.Triangle?Color.FromArgb(48,ink):pen.Color);
            if(x.Kind==Kind.Triangle) {
                using var path = TriangleContour(x, vertices);
                g.FillPath(brush, path);
                if (UsesSpline(x, vertices)) g.DrawPath(pen, path);
            }
            else if(x.Kind==Kind.Edge) g.DrawLine(pen,P(vertices[0]),P(vertices[1]));
            else g.FillEllipse(brush,vertices[0].X-4,vertices[0].Y-4,8,8);
        }
        foreach (var (group, chain) in splines)
        {
            using var path = ChainContour(chain);
            using var pen = new Pen(group == selected ? Color.DeepPink : Color.FromArgb(group.Ink), 2)
            {
                DashStyle = group.Style
            };
            g.DrawPath(pen, path);
        }
        if(Measurement() is {} m) { using var pen=new Pen(Color.DarkOrange,2){DashStyle=DashStyle.Dash}; g.DrawLine(pen,P(m.A),P(m.Foot)); }
    }
    private bool AllowClose() {
        if(!dirty) return true;
        var r=MessageBox.Show(this,"Сохранить геометрию?",Text,MessageBoxButtons.YesNoCancel);
        return r==DialogResult.No || r==DialogResult.Yes && Save();
    }
    private bool Save() {
        using var d=new SaveFileDialog { Filter="Геометрический проект|*.geom",DefaultExt="geom" };
        if(d.ShowDialog(this)!=DialogResult.OK)return false;
        try { File.WriteAllText(d.FileName,JsonSerializer.Serialize(scene)); dirty=false; return true; }
        catch(IOException ex){MessageBox.Show(this,ex.Message);return false;}
    }
    private void Open() {
        using var d=new OpenFileDialog { Filter="Геометрический проект|*.geom" };
        if(d.ShowDialog(this)!=DialogResult.OK || !AllowClose())return;
        try {
            var loaded=JsonSerializer.Deserialize<Scene>(File.ReadAllText(d.FileName)) ?? throw new InvalidDataException();
            var ids=loaded.Items.ToDictionary(x=>x.Id);
            foreach(var x in loaded.Items) {
                if(!Enum.IsDefined(x.Kind) || (int)x.Style is <0 or >2 || x.Links.Length!=(x.Kind==Kind.Edge?2:x.Kind==Kind.Triangle?3:0)
                    || x.Links.Any(id=>ids[id].Kind!=Kind.Point) || !float.IsFinite(x.X) || !float.IsFinite(x.Y)) throw new InvalidDataException();
                var seen=new HashSet<Guid>{x.Id}; var parent=x.Parent;
                while(parent is Guid id) { if(!seen.Add(id)||ids[id].Kind!=Kind.Group)throw new InvalidDataException(); parent=ids[id].Parent; }
            }
            scene=loaded; RefreshScene(null); dirty=false;
        } catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or ArgumentException or KeyNotFoundException or NullReferenceException) {MessageBox.Show(this,"Не удалось открыть проект. "+ex.Message);}
    }
}




