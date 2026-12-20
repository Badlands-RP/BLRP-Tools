using System.Drawing.Drawing2D;
using V = SharpDX.Vector3;

namespace BLRP.AudioOcclusion;

sealed partial class Blueprint
{
    PortalPopup? popup;
    bool popupRight;
    internal PointF PortalPoint(int k) => Project(Scene!.Portals[k].Center);

    public void ClosePopup()
    {
        popup?.Dispose();
        popup = null;
    }

    public void ShowPopup(PortalPopup editor, int k)
    {
        ClosePopup();
        popup = editor;
        popupRight = PortalPoint(k).X < Width / 2f;
        Controls.Add(editor);
        editor.Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f));
        PlacePopup();
        editor.BringToFront();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PlacePopup();
    }

    void PlacePopup()
    {
        if (popup == null) return;
        popup.Location = new Point(popupRight ? Math.Max(0, Width - popup.Width - 14) : 14, Math.Max(0, Height - popup.Height - 14));
    }

    bool PortalVisible(Interior scene, int k, int[] visible, float slice)
    {
        var p = scene.Portals[k];
        if (Orbit && !Cut) return true;
        return (visible.Contains((int)p.Data.roomFrom) || visible.Contains((int)p.Data.roomTo))
            && (scene.Levels.Length == 1 || scene.Shapes.Count == 0 || Math.Abs(p.Center.Z - slice) <= 3.5f);
    }

    // An MLO's corner winding defines the from-to normal. Keep depth in local
    // metres so that the same rectangle can be projected in plan and orbit.
    internal record Zone(V Start, V End, V HalfWidth, float Distance)
    {
        public V[] Corners => [Start - HalfWidth, Start + HalfWidth, End + HalfWidth, End - HalfWidth];
    }

    internal static IEnumerable<Zone> Zones(Interior scene, int k)
    {
        var portal = scene.Portals[k];
        var center = portal.Center;
        var corners = portal.Corners.Select(c => new V(c.X, c.Y, c.Z) - center).ToArray();
        V normal = V.Zero;
        for (int i = 0; i < corners.Length; i++) normal += V.Cross(corners[i], corners[(i + 1) % corners.Length]);
        if (normal.LengthSquared() < 1e-10f) yield break;
        normal.Normalize();
        var side = V.Cross(V.UnitZ, normal);
        if (side.LengthSquared() < 1e-5f) side = V.UnitX;
        side.Normalize();
        var halfWidth = side * Math.Max(.3f, corners.Max(v => Math.Abs(V.Dot(v, side))));
        foreach (var edge in scene.Edges.Where(e => e.Id == k))
        {
            float reach = scene.Reach(edge);
            if (reach <= 0) continue;
            V axis = scene.Direction(edge) == SoundDirection.FromTo ? normal : -normal;
            yield return new(center, center + axis * reach, halfWidth, reach);
        }
    }

    public void FitZone()
    {
        if (Scene == null || Selection < Scene.Rooms.Length || scale <= 0) return;
        var points = Zones(Scene, Selection - Scene.Rooms.Length).SelectMany(z => z.Corners).Select(Project).ToArray();
        if (points.Length == 0) { Fit(); return; }
        float x0 = points.Min(p => p.X), x1 = points.Max(p => p.X), y0 = points.Min(p => p.Y), y1 = points.Max(p => p.Y);
        float available = Width - (popup?.Width ?? 0) - 42;
        float growth = Math.Min((available - 74) / Math.Max(1, x1 - x0), (Height - 128) / Math.Max(1, y1 - y0));
        float next = Math.Clamp(zoom * growth, .005f, 24);
        float targetX = popupRight ? available / 2 + 12 : Width - available / 2 - 12;
        pan = new Point((int)(targetX - Width / 2f - ((x0 + x1 - Width) / 2 - pan.X) * next / zoom),
            (int)(-((y0 + y1 - Height) / 2 - pan.Y) * next / zoom));
        zoom = next;
        Invalidate();
    }

    void DrawZone(Graphics g, Interior scene, int k)
    {
        using var outline = new Pen(Passing, 1.75f) { DashStyle = DashStyle.Dash };
        using var cap = new AdjustableArrowCap(4, 5, true);
        using var arrow = new Pen(Passing, 2.5f) { CustomEndCap = cap };
        using var bg = new SolidBrush(Color.FromArgb(235, 13, 19, 37));
        using var text = new SolidBrush(Passing);
        var zones = Zones(scene, k).ToArray();
        var origin = PortalPoint(k);
        void Badge(PointF p, string label)
        {
            var size = g.MeasureString(label, Font);
            float x = Math.Max(3, Math.Min(Width - size.Width - 12, p.X - size.Width / 2));
            float y = Math.Max(30, Math.Min(Height - size.Height - 8, p.Y - size.Height / 2));
            g.FillRectangle(bg, x - 5, y - 3, size.Width + 10, size.Height + 6);
            g.DrawString(label, Font, text, x, y);
        }
        if (zones.Length == 0)
        {
            text.Color = Blocked;
            Badge(new(origin.X + 47, origin.Y - 22), "Blocked");
            return;
        }
        foreach (var zone in zones)
        {
            var end = Project(zone.End);
            var points = zone.Corners.Select(Project).ToArray();
            float dx = end.X - origin.X, dy = end.Y - origin.Y;
            float length = MathF.Sqrt(dx * dx + dy * dy);
            if (length < 1 || (!Orbit && Math.Abs(zone.End.Z - zone.Start.Z) > .98f * zone.Distance))
            {
                float offset = zone.End.Z > zone.Start.Z ? -26 : 26;
                Badge(new(origin.X, origin.Y + offset), $"{(offset < 0 ? "↑" : "↓")} {zone.Distance:0.#} m");
                continue;
            }
            using var gradient = new LinearGradientBrush(origin, end, Color.FromArgb(145, Passing), Color.FromArgb(24, Passing));
            g.FillPolygon(gradient, points);
            g.DrawPolygon(outline, points);
            float ux = dx / length, uy = dy / length;
            if (length > 20) g.DrawLine(arrow, origin.X + ux * 10, origin.Y + uy * 10, end.X, end.Y);
            var labelAt = new PointF(end.X + ux * 29, end.Y + uy * 23);
            // Keep the distance visible even when the full zone extends off screen.
            if (!ClientRectangle.Contains(Point.Round(labelAt)))
            {
                float d = Math.Min(ux == 0 ? float.MaxValue : ((ux > 0 ? Width - 42 : 42) - origin.X) / ux,
                    uy == 0 ? float.MaxValue : ((uy > 0 ? Height - 24 : 42) - origin.Y) / uy);
                labelAt = new(origin.X + ux * d, origin.Y + uy * d);
            }
            Badge(labelAt, $"{zone.Distance:0.#} m");
        }
    }
}
