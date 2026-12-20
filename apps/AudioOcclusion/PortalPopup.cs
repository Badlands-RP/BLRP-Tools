namespace BLRP.AudioOcclusion;

sealed class PortalPopup : Panel
{
    readonly Label readout = new() { TextAlign = ContentAlignment.MiddleRight, AutoSize = false };
    readonly Label heading = new() { TextAlign = ContentAlignment.MiddleLeft, AutoSize = false };
    readonly TrackBar slider = new()
    {
        Minimum = 0,
        Maximum = Link.MaxRange * 2,
        TickStyle = TickStyle.None,
        SmallChange = 1,
        LargeChange = 10,
        AutoSize = false,
        Cursor = Cursors.Hand,
        AccessibleName = "Portal zone guide in half metres"
    };
    readonly CheckBox glass = new() { Text = "Glass", AutoSize = true };
    readonly CheckBox door = new() { Text = "Door", AutoSize = true };
    readonly ComboBox flow;
    readonly SoundDirection[] directions;
    public PortalPopup(Interior scene, int portalId, ComboBox direction, Action changed, Action fit, Action close)
    {
        var link = scene.Mix.Links[portalId];
        var edges = scene.Edges.Where(e => e.Id == portalId).OrderBy(e => e.From == 0).ToArray();
        var first = edges[0];
        bool exterior = first.To == 0;
        directions = [SoundDirection.Both, scene.Direction(first), scene.Direction(edges[1])];
        flow = direction;
        flow.AccessibleName = "Sound direction";
        string Side(int room) => $"R{room} {scene.Rooms[room].RoomName}";
        flow.Items.Add("Both ways");
        flow.Items.Add(exterior ? "Inside → outside only" : $"{Side(first.From)} → {Side(first.To)}");
        flow.Items.Add(exterior ? "Outside → inside only" : $"{Side(first.To)} → {Side(first.From)}");
        flow.SelectedIndex = Array.IndexOf(directions, link.Direction);
        heading.Text = $"PORTAL  {portalId:D2}";
        var dismiss = new Button { Text = "×", AccessibleName = "Close portal editor", Cursor = Cursors.Hand, TabStop = true };
        var fitButton = new Button { Text = "Fit zone", Cursor = Cursors.Hand };
        var reachLabel = new Label { Text = "Zone guide", AutoSize = true };
        var note = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        var min = new Label { Text = "Off", AutoSize = true };
        var max = new Label { Text = $"{Link.MaxRange} m", AutoSize = true };
        glass.CheckState = link.Objects.Select(o => o.Glass).Distinct().Count() > 1 ? CheckState.Indeterminate :
            (link.Objects.FirstOrDefault()?.Glass ?? link.Glass) ? CheckState.Checked : CheckState.Unchecked;
        door.Visible = link.Objects.Length > 0;
        door.CheckState = link.Objects.Select(o => o.Door).Distinct().Count() > 1 ? CheckState.Indeterminate :
            link.Objects.Any(o => o.Door) ? CheckState.Checked : CheckState.Unchecked;

        Size = new(292, 265);
        heading.SetBounds(16, 9, 184, 28);
        dismiss.SetBounds(247, 9, 30, 26);
        reachLabel.Location = new(15, 48);
        readout.SetBounds(138, 40, 139, 28);
        slider.SetBounds(9, 69, 274, 30);
        min.Location = new(15, 100);
        max.Location = new(236, 100);
        note.SetBounds(16, 124, 260, 46);
        flow.SetBounds(16, 176, 260, 26);
        glass.Location = new(16, 221);
        door.Location = new(98, 221);
        fitButton.SetBounds(186, 215, 90, 30);
        Controls.AddRange([heading, readout, dismiss, fitButton, reachLabel, min, max, note, flow, glass, door, slider]);
        BackColor = BlrpTheme.Card;
        BlrpTheme.Apply(Controls);
        heading.Font = new Font(heading.Font.FontFamily, 11, FontStyle.Bold);
        readout.Font = new Font(readout.Font.FontFamily, 11, FontStyle.Bold);
        readout.BackColor = Color.Transparent;
        slider.BackColor = BlrpTheme.Card;
        dismiss.BackColor = fitButton.BackColor = BlrpTheme.Input;
        min.ForeColor = Blueprint.Blocked;
        max.ForeColor = Blueprint.Passing;
        void RefreshValue()
        {
            float distance = edges.Max(scene.Reach);
            readout.Text = distance > 0 ? $"{distance:0.#} m" : "Blocked";
            note.Text = !edges.Any(scene.Allows) ? "Both paths removed for this portal." :
                (link.Objects.Length == 0 ? "Uses shared room loss." :
                    $"Max occlusion  {link.Objects.Max(o => o.Loss)}%") +
                "\nSound can travel farther.";
            readout.ForeColor = distance > 0 ? Blueprint.Passing : Blueprint.Blocked;
            heading.ForeColor = readout.ForeColor;
            Invalidate();
        }
        slider.Value = (int)Math.Round(edges.Max(scene.Reach) * 2);
        RefreshValue();
        bool syncing = false;
        slider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            link.SetRange(slider.Value);
            RefreshValue();
            changed();
        };
        flow.SelectedIndexChanged += (_, _) =>
        {
            if (flow.SelectedIndex < 0) return;
            link.Direction = directions[flow.SelectedIndex];
            // Legacy mixes may have independent room losses in each direction.
            syncing = true;
            slider.Value = (int)Math.Round(edges.Max(scene.Reach) * 2);
            syncing = false;
            RefreshValue();
            changed();
        };
        glass.CheckedChanged += (_, _) => { link.SetGlass(glass.Checked); changed(); };
        door.CheckedChanged += (_, _) => { foreach (var o in link.Objects) o.Door = door.Checked; changed(); };
        fitButton.Click += (_, _) => fit();
        dismiss.Click += (_, _) => close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var edge = new Pen(readout.ForeColor);
        e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        e.Graphics.DrawLine(edge, 0, 1, Width, 1);
    }
}
