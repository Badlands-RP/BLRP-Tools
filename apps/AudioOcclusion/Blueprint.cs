using System.Drawing.Drawing2D;
using V = SharpDX.Vector3;

namespace BLRP.AudioOcclusion;

sealed partial class Blueprint : Control
{
    public Interior? Scene;
    public Collision? Mesh;
    public int Floor, Source, Selection;
    public V Emitter;
    public const int NormalRange = 4, NormalVolume = 100;
    public float Range = NormalRange, Volume = NormalVolume;
    public bool Orbit, Cut, Heat = true;
    public Action<int>? Pick, ScrollFloor;
    public Action? Moved;
    float zoom = 1, yaw = -.55f, pitch = .72f, scale;
    Point pan, down, last;
    V center;
    readonly List<(int Index, RectangleF Area)> targets = [];
    readonly Dictionary<int, GraphicsPath> shapes = [];
    void ClearShapes()
    {
        foreach (var path in shapes.Values) path.Dispose();
        shapes.Clear();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) ClearShapes();
        base.Dispose(disposing);
    }
    static readonly Color Mint = Color.FromArgb(97, 235, 194), Gold = Color.FromArgb(255, 193, 98);
    internal static readonly Color Passing = Color.FromArgb(255, 219, 60), Blocked = Color.FromArgb(255, 78, 87);
    public Blueprint()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(13, 20, 42);
        DoubleBuffered = ResizeRedraw = true;
        Cursor = Cursors.Cross;
    }

    public void Fit()
    {
        pan = Point.Empty;
        zoom = 1;
        Invalidate();
    }

    PointF Project(V p)
    {
        p -= center;
        float x = p.X, y = p.Y;
        if (Orbit)
        {
            x = p.X * MathF.Cos(yaw) - p.Y * MathF.Sin(yaw);
            y = (p.X * MathF.Sin(yaw) + p.Y * MathF.Cos(yaw)) * MathF.Sin(pitch) + p.Z * MathF.Cos(pitch);
        }
        return new(Width / 2f + pan.X + x * scale, Height / 2f + pan.Y - y * scale);
    }

    V Local(PointF p, float z) => new(center.X + (p.X - Width / 2f - pan.X) / scale,
        center.Y - (p.Y - Height / 2f - pan.Y) / scale, z);

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Orbit && ModifierKeys != Keys.Control) ScrollFloor?.Invoke(Math.Sign(e.Delta));
        else
        {
            float next = Math.Clamp(zoom * MathF.Pow(1.15f, e.Delta / 120f), .005f, 24);
            pan = new((int)(pan.X * next / zoom), (int)(pan.Y * next / zoom));
            zoom = next;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        down = last = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.None) return;
        int dx = e.X - last.X, dy = e.Y - last.Y;
        if (Orbit && e.Button == MouseButtons.Left)
        {
            yaw += dx * .01f;
            pitch = Math.Clamp(pitch + dy * .01f, -1.54f, 1.54f);
        }
        else if (e.Button != MouseButtons.Right)
            pan.Offset(dx, dy);
        last = e.Location;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (Scene == null || Math.Abs(e.X - down.X) + Math.Abs(e.Y - down.Y) > 4) return;
        SelectAt(e.Location, e.Button);
    }

    internal void SelectAt(Point location, MouseButtons button)
    {
        if (Scene == null) return;
        using var pen = new Pen(Color.White, 14) { LineJoin = LineJoin.Round };
        var hits = targets.Where(t => t.Area.Contains(location) &&
            (!shapes.TryGetValue(t.Index, out var path) || path.IsVisible(location) ||
             (t.Index >= Scene.Rooms.Length && path.IsOutlineVisible(location, pen))));
        if (button == MouseButtons.Right && !Orbit)
        {
            int room = hits.FirstOrDefault(t => t.Index < Scene.Rooms.Length).Index;
            Source = room;
            Emitter = Local(location, room == 0 ? Scene.Levels[Floor] + 1.35f : HeightAt(room));
            Moved?.Invoke();
            Invalidate();
        }
        else if (button == MouseButtons.Left)
        {
            var picked = hits.FirstOrDefault();
            Pick?.Invoke(picked.Index == 0 ? Source : picked.Index);
        }
    }

    float HeightAt(int i)
    {
        if (Scene!.ShapeAt(i, Floor) is { } shape) return shape.Z + 1.35f;
        var room = Scene!.Rooms[i];
        return Math.Min(room.BBMax.Z, Math.Max(room.BBMin.Z, Scene.Levels[Floor]) + 1.35f);
    }

    public float Level(Arrival a, V p, int room)
    {
        float d = V.Distance(a.Origin, p);
        var mix = Scene!.Mix.Rooms[room];
        float fade = a.Steps == 0 || d <= mix.Distance ? 1 : Math.Max(0, 1 - (d - mix.Distance) / Math.Max(.01f, mix.Fade));
        float attenuation = 1 - (a.Distance + d) / Range;
        return Volume * a.Gain * Math.Max(0, attenuation) * fade;
    }

    void DrawHeat(Graphics g, SolidBrush fill, RectangleF bounds, int room, float z, List<Arrival> hits)
    {
        if (!Heat || hits.Count == 0 || Volume == 0) return;
        // Even a route through several portals cannot reach beyond the free-field circle.
        var origin = Project(Emitter);
        float radius = Range * scale;
        var clip = RectangleF.Intersect(bounds, ClientRectangle);
        clip.Intersect(new RectangleF(origin.X - radius, origin.Y - radius, 2 * radius, 2 * radius));
        for (float y = clip.Top; y < clip.Bottom; y += 5)
            for (float x = clip.Left; x < clip.Right; x += 5)
            {
                float w = Math.Min(5, clip.Right - x), h = Math.Min(5, clip.Bottom - y);
                var p = Local(new(x + w / 2, y + h / 2), z);
                float v = 0;
                foreach (var hit in hits) v = Math.Max(v, Level(hit, p, room));
                if (v <= 0) continue;
                fill.Color = Color.FromArgb((int)(60 + 1.85f * v), (int)(40 + v * .55f), (int)(110 + v * 1.35f), 205);
                g.FillRectangle(fill, x, y, w, h);
            }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        targets.Clear();
        ClearShapes();
        if (Width < 60 || Height < 60) return;
        using var grid = new Pen(Color.FromArgb(27, 40, 69));
        using var ink = new SolidBrush(BlrpTheme.AccentLight);
        using var title = new Font(Font.FontFamily, 13, FontStyle.Bold);
        using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var s = Scene;
        if (s == null)
        {
            for (int x = 0; x < Width; x += 32) g.DrawLine(grid, x, 0, x, Height);
            for (int y = 0; y < Height; y += 32) g.DrawLine(grid, 0, y, Width, y);
            g.DrawString("Open or drop a map folder", title, ink, Width / 2, Height / 2 - 18, centered);
            g.DrawString("Choose the resource containing fxmanifest.lua and stream", Font, Brushes.White, Width / 2, Height / 2 + 14, centered);
            return;
        }

        var rooms = s.Rooms.Skip(1).ToArray();
        V lo = rooms.Select(r => r.BBMin).Aggregate(V.Min), hi = rooms.Select(r => r.BBMax).Aggregate(V.Max);
        if (Mesh != null && (Orbit || s.Shapes.Count > 0))
        {
            lo = Mesh.Min;
            hi = Mesh.Max;
        }
        if (!Orbit)
        {
            var margin = new V(NormalRange, NormalRange, 0);
            lo -= margin;
            hi += margin;
        }
        center = (lo + hi) / 2;
        scale = zoom * (Orbit ? Math.Min(Width - 48, Height - 48) / (hi - lo).Length() :
            Math.Min((Width - 48) / (hi.X - lo.X), (Height - 48) / (hi.Y - lo.Y)));
        var arrivals = s.Trace(Source, Emitter, Range);
        var visible = Enumerable.Range(1, rooms.Length).Where(i => (Orbit && !Cut) || s.Visible(i, Floor))
            .OrderBy(i => s.Shapes.ContainsKey(i)).ThenByDescending(i => rooms[i - 1].BBSize.X * rooms[i - 1].BBSize.Y).ToArray();
        if (!Orbit)
        {
            float step = scale * MathF.Pow(10, MathF.Ceiling(MathF.Log10(18 / scale)));
            var zero = Project(V.Zero);
            if (!float.IsFinite(step) || step < 1) return;
            for (float x = zero.X % step; x < Width; x += step) g.DrawLine(grid, x, 0, x, Height);
            for (float y = zero.Y % step; y < Height; y += step) g.DrawLine(grid, 0, y, Width, y);
        }
        float slice = s.Levels[Floor] + 1.35f;
        if (Orbit && Mesh != null)
        {
            float Depth(V v) => v.Z * MathF.Sin(pitch) - (v.X * MathF.Sin(yaw) + v.Y * MathF.Cos(yaw)) * MathF.Cos(pitch);
            using var face = new SolidBrush(Color.White);
            foreach (var t in Mesh.Triangles.Where(t => !Cut || t.Min(v => v.Z) <= slice)
                .OrderBy(t => Depth(t[0] + t[1] + t[2])))
            {
                var n = V.Normalize(V.Cross(t[1] - t[0], t[2] - t[0]));
                int light = float.IsFinite(n.Z) ? (int)(65 * Math.Abs(n.Z) + 25 * Math.Abs(n.X)) : 0;
                face.Color = Color.FromArgb(32 + light, 51 + light, 82 + light);
                var points = t.Select(Project).ToArray();
                g.FillPolygon(face, points);
            }
        }
        using var outline = new Pen(BlrpTheme.AccentLight, 1.5f);
        using var fill = new SolidBrush(Color.White);
        var badges = new List<(PointF At, string Text, int Id)>();
        foreach (int i in visible)
        {
            var r = s.Rooms[i];
            outline.Color = i == Selection ? Gold : BlrpTheme.AccentLight;
            outline.Width = i == Selection ? 3 : 1.25f;
            var marker = s.ShapeAt(i, Floor)?.Center ?? s.Anchor(i);
            if (!Orbit) marker.Z = HeightAt(i);
            var at = Project(marker);
            float reading = 0;
            foreach (var h in arrivals[i]) reading = Math.Max(reading, Level(h, marker, i));
            if (Orbit)
            {
                var corners = new SharpDX.BoundingBox(r.BBMin, r.BBMax).GetCorners().Select(Project).ToArray();
                for (int k = 0; Mesh == null && k < 4; k++)
                {
                    int j = (k + 1) % 4;
                    g.DrawLine(outline, corners[k], corners[j]);
                    g.DrawLine(outline, corners[k + 4], corners[j + 4]);
                    g.DrawLine(outline, corners[k], corners[k + 4]);
                }
                targets.Insert(0, (i, new(at.X - 24, at.Y - 12, 48, 24)));
            }
            else
            {
                var a = Project(r.BBMin);
                var b = Project(r.BBMax);
                var rect = RectangleF.FromLTRB(a.X, b.Y, b.X, a.Y);
                var state = g.Save();
                if (s.ShapeAt(i, Floor) is { } shape)
                {
                    var path = new GraphicsPath(FillMode.Winding);
                    foreach (var face in shape.Faces) path.AddPolygon(face.Select(Project).ToArray());
                    shapes[i] = path;
                    rect = path.GetBounds();
                    g.SetClip(path, CombineMode.Intersect);
                }
                targets.Insert(0, (i, rect));
                fill.Color = Color.FromArgb(105, 38, 56, 92);
                g.FillRectangle(fill, rect);
                DrawHeat(g, fill, rect, i, HeightAt(i), arrivals[i]);
                g.Restore(state);
                if (!shapes.ContainsKey(i)) g.DrawRectangle(outline, rect.X, rect.Y, rect.Width, rect.Height);
                else if (i == Selection) g.DrawEllipse(outline, at.X - 12, at.Y - 12, 24, 24);
            }
            if (Orbit && Mesh != null && i != Selection && i != Source) continue;
            string level = Heat && !Orbit ? (reading is > 0 and < 1 ? "  <1%" : $"  {reading:F0}%") : "";
            badges.Add((at, $"{i} {r.RoomName}{level}", i));
        }

        if (!Orbit && Heat && arrivals[0].Count > 0)
        {
            // Room zero is the space outside the same footprints used for source placement.
            var state = g.Save();
            foreach (var (id, rect) in targets)
                if (shapes.TryGetValue(id, out var path)) g.SetClip(path, CombineMode.Exclude);
                else g.SetClip(rect, CombineMode.Exclude);
            DrawHeat(g, fill, ClientRectangle, 0, slice, arrivals[0]);
            g.Restore(state);
        }
        if (!Orbit && Mesh != null)
        {
            using var wall = new Pen(Color.FromArgb(165, 204, 224, 255), 2);
            foreach (var t in Mesh.Triangles)
            {
                PointF? start = null;
                for (int k = 0; k < 3; k++)
                {
                    V a = t[k], b = t[(k + 1) % 3];
                    if ((a.Z < slice) == (b.Z < slice)) continue;
                    var end = Project(V.Lerp(a, b, (slice - a.Z) / (b.Z - a.Z)));
                    if (start.HasValue) g.DrawLine(wall, start.Value, end);
                    start = end;
                }
            }
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Heat && (Orbit || ((Source == 0 || visible.Contains(Source)) && Math.Abs(Emitter.Z - slice) < 2)))
        {
            var p = Project(Emitter);
            using var ring = new Pen(Mint, 1.5f) { DashStyle = DashStyle.Dash };
            float radius = Range * scale;
            if (!Orbit && radius < 100000) g.DrawEllipse(ring, p.X - radius, p.Y - radius, radius * 2, radius * 2);
            fill.Color = Mint;
            g.FillEllipse(fill, p.X - 7, p.Y - 7, 14, 14);
            g.DrawEllipse(Pens.White, p.X - 10, p.Y - 10, 20, 20);
        }
        if (Selection >= s.Rooms.Length && PortalVisible(s, Selection - s.Rooms.Length, visible, slice))
            DrawZone(g, s, Selection - s.Rooms.Length);
        var labels = new List<RectangleF>();
        foreach (var (p, label, id) in badges.OrderByDescending(b => b.Id == Selection).ThenByDescending(b => b.Id == Source))
        {
            var size = g.MeasureString(label, Font);
            float y = p.Y + (Source == id ? 22 : 0);
            var area = new RectangleF(p.X - size.Width / 2 - 4, y - size.Height / 2 - 2, size.Width + 8, size.Height + 4);
            if (labels.Any(l => l.IntersectsWith(area)))
            {
                if (id != Source) continue;
                area.Offset(0, 22);
                y += 22;
            }
            labels.Add(area);
            fill.Color = Color.FromArgb(200, 10, 16, 35);
            g.FillRectangle(fill, p.X - size.Width / 2 - 4, y - size.Height / 2 - 2, size.Width + 8, size.Height + 4);
            ink.Color = Selection == id ? Gold : Color.White;
            g.DrawString(label, Font, ink, p.X, y, centered);
        }
        foreach (int k in Enumerable.Range(0, s.Portals.Length))
        {
            var portal = s.Portals[k];
            if (!PortalVisible(s, k, visible, slice)) continue;
            int id = s.Rooms.Length + k;
            var points = portal.Corners.Select(c => Project(new(c.X, c.Y, c.Z))).ToArray();
            var p = Project(portal.Center);
            var link = s.Mix.Links[k];
            bool passes = s.Edges.Any(e => e.Id == k && s.Reach(e) > 0);
            outline.Color = passes ? Passing : Blocked;
            outline.Width = Orbit ? 2 : 5;
            g.DrawPolygon(outline, points);
            fill.Color = outline.Color;
            if (Selection == id) g.DrawEllipse(Pens.White, p.X - 11, p.Y - 11, 22, 22);
            if (link.Glass || link.Objects.Any(o => o.Glass))
                g.FillPolygon(fill, new PointF[] { new(p.X, p.Y - 9), new(p.X + 9, p.Y), new(p.X, p.Y + 9), new(p.X - 9, p.Y) });
            else g.FillEllipse(fill, p.X - 7, p.Y - 7, 14, 14);
            if (!passes)
            {
                using var cross = new Pen(BackColor, 2);
                g.DrawLine(cross, p.X - 3, p.Y - 3, p.X + 3, p.Y + 3);
                g.DrawLine(cross, p.X - 3, p.Y + 3, p.X + 3, p.Y - 3);
            }
            var path = new GraphicsPath();
            path.AddPolygon(points);
            shapes[id] = path;
            var hit = path.GetBounds();
            hit.Inflate(8, 8);
            targets.Insert(0, (id, hit));
        }
        ink.Color = BlrpTheme.AccentLight;
        g.DrawString(Orbit ? $"3D   /   {Mesh?.Triangles.Count ?? 0:N0} triangles" :
            $"PLAN   /   Z {s.Levels[Floor]:+0.00;-0.00;0} m   /   grid {Math.Pow(10, Math.Ceiling(Math.Log10(18 / scale))):G3} m", Font, ink, 10, 9);
    }
}
