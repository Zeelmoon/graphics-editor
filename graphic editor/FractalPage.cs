using System.Numerics;
using System.Drawing.Drawing2D;

namespace graphic_editor;

internal sealed class FractalPage : UserControl
{
    private sealed class Surface : Panel
    {
        public Surface() { DoubleBuffered=true; ResizeRedraw=true; BackColor=Color.White; }
    }

    private readonly Surface paper = new() { Dock=DockStyle.Fill };
    private readonly ComboBox mode = new() { DropDownStyle=ComboBoxStyle.DropDownList };
    private readonly NumericUpDown steps = Number(0,8,4);
    private readonly NumericUpDown low = Number(-500,500,0);
    private readonly NumericUpDown high = Number(-500,500,80);
    private readonly Label range = new() { AutoSize=true };
    private readonly Label hint = new() { AutoSize=true, MaximumSize=new Size(205,0) };
    private readonly List<TerrainFace> outline = [];
    private readonly List<Vector2> corners = [];
    private readonly List<Vector2> trunk = [];
    private List<TerrainFace> terrain = [];
    private List<Branch> branches = [];
    private readonly (int Steps,int Low,int High)[] settings = [(4,0,80),(7,15,40)];
    private int current;
    private float altitudeMin, altitudeMax;
    private bool TreeMode => current==1;

    public FractalPage()
    {
        var side=new FlowLayoutPanel { Dock=DockStyle.Left, Width=235, Padding=new Padding(12),
            AutoScroll=true, WrapContents=false, FlowDirection=FlowDirection.TopDown, BackColor=Color.WhiteSmoke };
        mode.Items.AddRange(["Местность","Дерево"]); mode.SelectedIndex=0;
        side.Controls.Add(mode);
        side.Controls.Add(new Label { Text="Число итераций", AutoSize=true }); side.Controls.Add(steps);
        side.Controls.Add(range);
        var values=new FlowLayoutPanel { AutoSize=true, WrapContents=false };
        values.Controls.Add(low); values.Controls.Add(high); side.Controls.Add(values);
        void Button(string name, Action action) {
            var button=new Button { Text=name, AutoSize=true }; button.Click+=(_,_)=>action(); side.Controls.Add(button);
        }
        Button("Сгенерировать",Generate);
        Button("Редактировать эскиз",()=>{ ClearResult(); UpdateView(); });
        Button("Отменить шаг эскиза",Undo);
        Button("Очистить эскиз",()=>{ ClearResult(); if(TreeMode) trunk.Clear(); else { outline.Clear(); corners.Clear(); } UpdateView(); });
        side.Controls.Add(hint); Controls.Add(paper); Controls.Add(side);
        mode.SelectedIndexChanged+=(_,_)=>{
            settings[current]=((int)steps.Value,(int)low.Value,(int)high.Value);
            current=mode.SelectedIndex;
            low.Minimum=high.Minimum=TreeMode?0:-500;
            low.Maximum=high.Maximum=TreeMode?180:500;
            steps.Maximum=TreeMode?13:8;
            var saved=settings[current]; steps.Value=saved.Steps; low.Value=saved.Low; high.Value=saved.High;
            UpdateView();
        };
        paper.MouseDown+=(_,e)=>{ if(e.Button==MouseButtons.Left) Add(new Vector2(e.X,e.Y)); };
        paper.Paint+=(_,e)=>Render(e.Graphics);
        UpdateView();
    }

    private static NumericUpDown Number(int min,int max,int value)=>new(){ Minimum=min,Maximum=max,Value=value,Width=87 };
    private void ClearResult() { if(TreeMode) branches.Clear(); else terrain.Clear(); }
    private void UpdateView()
    {
        range.Text=TreeMode?"Угол ветвления, от / до (°)":"Высота, от / до (пикс.)";
        hint.Text=TreeMode ? trunk.Count switch {
            0=>"Щёлкните в основании ствола.",1=>"Щёлкните в вершине ствола.",_=>"Ствол задан. Выберите число итераций и нажмите «Сгенерировать»."
        } : $"Исходных треугольников: {outline.Count}. Укажите вершину {corners.Count+1} из 3. Для общей вершины щёлкните рядом с существующей.";
        bool preview=TreeMode?branches.Count>0:terrain.Count>0;
        if(preview) hint.Text=TreeMode?$"Ветвей: {branches.Count}. Для нового варианта повторите генерацию.":$"Граней: {terrain.Count}. Для нового варианта повторите генерацию.";
        paper.Cursor=preview?Cursors.Default:Cursors.Cross;
        paper.Invalidate();
    }
    private void Add(Vector2 p)
    {
        if(TreeMode) {
            if(branches.Count>0 || trunk.Count==2 || trunk.Contains(p))return;
            trunk.Add(p);
        } else {
            if(terrain.Count>0)return;
            foreach(var t in outline) {
                var snap=new[]{t.A,t.B,t.C}.Select(v=>new Vector2(v.X,v.Y)).FirstOrDefault(v=>Vector2.Distance(v,p)<=7,new Vector2(float.NaN));
                if(!float.IsNaN(snap.X)){ p=snap; break; }
            }
            if(corners.Contains(p))return;
            if(corners.Count==2 && !Scene.Valid(corners[0],corners[1],p)){ hint.Text="Третья вершина должна лежать вне прямой."; return; }
            corners.Add(p);
            if(corners.Count==3) {
                outline.Add(new(new(corners[0],0),new(corners[1],0),new(corners[2],0))); corners.Clear();
            }
        }
        UpdateView();
    }
    private void Undo()
    {
        ClearResult();
        if(TreeMode) { if(trunk.Count>0)trunk.RemoveAt(trunk.Count-1); }
        else if(corners.Count>0)corners.RemoveAt(corners.Count-1);
        else if(outline.Count>0)outline.RemoveAt(outline.Count-1);
        UpdateView();
    }
    private void Generate()
    {
        if(low.Value>high.Value){hint.Text="Нижняя граница должна быть меньше или равна верхней.";return;}
        if(TreeMode) {
            if(trunk.Count!=2){UpdateView();return;}
            branches=FractalGenerator.Tree(trunk[0],trunk[1],(int)steps.Value,(float)low.Value,(float)high.Value,Random.Shared);
        } else {
            if(outline.Count==0 || corners.Count!=0){hint.Text="Завершите исходный треугольник перед генерацией.";return;}
            try { terrain=FractalGenerator.Terrain(outline,(int)steps.Value,(float)low.Value,(float)high.Value,Random.Shared); }
            catch(ArgumentException ex){hint.Text=ex.Message;return;}
            altitudeMin=(float)low.Value; altitudeMax=(float)high.Value;
        }
        UpdateView();
    }
    private static PointF P(Vector2 v)=>new(v.X,v.Y);
    private static PointF Project(Vector3 v)=>new(v.X,v.Y*0.65f-v.Z);
    private void Fit(Graphics g,IEnumerable<PointF> points)
    {
        float left=float.MaxValue,top=float.MaxValue,right=float.MinValue,bottom=float.MinValue;
        foreach(var p in points) {left=Math.Min(left,p.X);right=Math.Max(right,p.X);top=Math.Min(top,p.Y);bottom=Math.Max(bottom,p.Y);}
        var scale=Math.Max(0.01f,Math.Min((paper.Width-40)/Math.Max(1,right-left),(paper.Height-40)/Math.Max(1,bottom-top)));
        g.TranslateTransform(paper.Width/2f,paper.Height/2f); g.ScaleTransform(scale,scale); g.TranslateTransform(-(left+right)/2,-(top+bottom)/2);
    }
    private void Render(Graphics g)
    {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(TreeMode && branches.Count>0) {
            Fit(g,branches.Select(b=>P(b.End)).Prepend(P(branches[0].Start)));
            using var pen=new Pen(Color.SaddleBrown){StartCap=LineCap.Round,EndCap=LineCap.Round};
            foreach(var b in branches){pen.Width=b.Width;pen.Color=b.Width<=1.5f?Color.SeaGreen:Color.SaddleBrown;g.DrawLine(pen,P(b.Start),P(b.End));}
        } else if(!TreeMode && terrain.Count>0) {
            Fit(g,terrain.SelectMany(t=>new[]{Project(t.A),Project(t.B),Project(t.C)}));
            g.SmoothingMode=SmoothingMode.None;
            using var brush=new SolidBrush(Color.White);
            var points=new PointF[3];
            foreach(var t in terrain){
                float h=Math.Clamp(((t.A.Z+t.B.Z+t.C.Z)/3-altitudeMin)/Math.Max(1,altitudeMax-altitudeMin),0,1);
                var normal=Vector3.Normalize(Vector3.Cross(t.B-t.A,t.C-t.A));
                if(normal.Z<0) normal=-normal;
                float light=0.72f+0.28f*Vector3.Dot(normal,new Vector3(-0.4f,-0.4f,0.8f));
                brush.Color=Color.FromArgb((int)((54+183*h)*light),(int)((132+100*h)*light),(int)((95+130*h)*light));
                points[0]=Project(t.A);points[1]=Project(t.B);points[2]=Project(t.C);g.FillPolygon(brush,points);
            }
        } else {
            if(!TreeMode)foreach(var t in outline){
                PointF[] triangle=[new(t.A.X,t.A.Y),new(t.B.X,t.B.Y),new(t.C.X,t.C.Y)];
                g.FillPolygon(Brushes.Honeydew,triangle);g.DrawPolygon(Pens.SeaGreen,triangle);
                foreach(var p in triangle)g.FillEllipse(Brushes.SeaGreen,p.X-3,p.Y-3,6,6);
            }
            var sketch=TreeMode?trunk:corners;
            if(sketch.Count==2)g.DrawLine(Pens.RoyalBlue,P(sketch[0]),P(sketch[1]));
            foreach(var p in sketch)g.FillEllipse(Brushes.RoyalBlue,p.X-4,p.Y-4,8,8);
        }
    }
}
