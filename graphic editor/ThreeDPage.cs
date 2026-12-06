using System.Drawing.Drawing2D;
using System.Numerics;

namespace graphic_editor;

internal sealed class ThreeDPage : UserControl
{
    private sealed record Mesh(Vector3[] Vertices, int[][] Faces);

    private static readonly Mesh Cube = new(
        [new(-1, -1, -1), new(1, -1, -1), new(1, 1, -1), new(-1, 1, -1),
         new(-1, -1, 1), new(1, -1, 1), new(1, 1, 1), new(-1, 1, 1)],
        [[0, 3, 2, 1], [4, 5, 6, 7], [0, 4, 7, 3], [1, 2, 6, 5], [0, 1, 5, 4], [3, 7, 6, 2]]);

    private static readonly Mesh Pyramid = new(
        [new(-1, -0.75f, -1), new(1, -0.75f, -1), new(1, -0.75f, 1),
         new(-1, -0.75f, 1), new(0, 1.25f, 0)],
        [[0, 1, 2, 3], [0, 4, 1], [1, 4, 2], [2, 4, 3], [3, 4, 0]]);

    public ThreeDPage()
    {
        var view = new Viewport { Dock = DockStyle.Fill };
        var toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        var figures = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        figures.Items.AddRange(["Куб", "Пирамида"]);
        figures.SelectedIndex = 0;
        figures.SelectedIndexChanged += (_, _) => view.ShowMesh(figures.SelectedIndex == 1 ? Pyramid : Cube);
        toolbar.Items.Add(new ToolStripLabel("Фигура"));
        toolbar.Items.Add(figures);
        toolbar.Items.Add("Сбросить вид", null, (_, _) => view.ResetView());

        var status = new StatusStrip();
        status.Items.Add(new ToolStripStatusLabel("Вращение — левая кнопка мыши. Масштаб — колёсико."));
        Controls.Add(view);
        Controls.Add(status);
        Controls.Add(toolbar);
    }

    private sealed class Viewport : Control
    {
        private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-0.4f, 0.8f, 1));
        private Mesh mesh = Cube;
        private float yaw;
        private float pitch;
        private float zoom;
        private Point? dragOrigin;

        public Viewport()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.White;
            Cursor = Cursors.Hand;
            AccessibleName = "Просмотр 3D-фигуры";
            ResetView();
        }

        public void ShowMesh(Mesh figure)
        {
            mesh = figure;
            Invalidate();
        }

        public void ResetView()
        {
            yaw = 0.55f;
            pitch = 0.38f;
            zoom = 1;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rotation = Matrix4x4.CreateFromYawPitchRoll(yaw, pitch, 0);
            var vertices = mesh.Vertices.Select(vertex => Vector3.Transform(vertex, rotation)).ToArray();
            float scale = Math.Min(ClientSize.Width, ClientSize.Height) * 0.28f * zoom;
            var camera = new Vector3(0, 0, 5);
            var projected = vertices.Select(vertex =>
            {
                float perspective = scale * camera.Z / (camera.Z - vertex.Z);
                return new PointF(ClientSize.Width / 2f + vertex.X * perspective,
                                  ClientSize.Height / 2f - vertex.Y * perspective);
            }).ToArray();

            using var outline = new Pen(Color.FromArgb(35, 67, 110), 1.5f);
            foreach (var face in mesh.Faces)
            {
                Vector3 origin = vertices[face[0]];
                Vector3 normal = Vector3.Normalize(Vector3.Cross(
                    vertices[face[1]] - origin, vertices[face[2]] - origin));
                if (Vector3.Dot(normal, camera - origin) <= 0)
                    continue;

                float brightness = 0.45f + 0.55f * Math.Max(0, Vector3.Dot(normal, Light));
                using var fill = new SolidBrush(Color.FromArgb(
                    (int)(95 * brightness), (int)(163 * brightness), (int)(240 * brightness)));
                PointF[] polygon = face.Select(index => projected[index]).ToArray();
                e.Graphics.FillPolygon(fill, polygon);
                e.Graphics.DrawPolygon(outline, polygon);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
                return;

            Focus();
            Capture = true;
            dragOrigin = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragOrigin is not Point origin)
                return;

            yaw = MathF.IEEERemainder(yaw + (e.X - origin.X) * 0.012f, MathF.Tau);
            pitch = MathF.IEEERemainder(pitch + (e.Y - origin.Y) * 0.012f, MathF.Tau);
            dragOrigin = e.Location;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
                Capture = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture)
                dragOrigin = null;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            zoom = Math.Clamp(zoom * MathF.Pow(1.12f, e.Delta / 120f), 0.35f, 2.5f);
            Invalidate();
        }
    }
}
