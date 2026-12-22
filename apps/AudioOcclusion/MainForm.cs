namespace BLRP.AudioOcclusion;

sealed partial class MainForm : Form
{
    readonly Blueprint view = new();
    readonly ComboBox interiors = Choice(), placements = Choice(), levels = Choice(), selection = Choice();
    readonly FlowLayoutPanel inspector = Stack();
    readonly Label status = Caption("Open or drop a map folder to begin"), source = Caption("No source");
    readonly CheckBox cut = new() { Text = "Cut roof", AutoSize = true, Enabled = false };
    readonly Button orbit = Button("3D view");
    StreamFolder? folder;
    readonly Button export = Button("Export FiveM…");
    readonly Button summary = Button("Files");
    string[] fileNotes = [];
    string[] bounds = [];
    string? saved;
    int current = -1;
    bool updating, loading;
    Interior? Scene => view.Scene;
    static Button Button(string label) => new() { Text = label, AutoSize = true, Height = 32, Padding = new(6, 2, 6, 2), Cursor = Cursors.Hand };
    sealed class Picker : ComboBox
    {
        public Picker()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            SelectedIndexChanged += (_, _) => Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BlrpTheme.Input);
            int arrow = Width - 14, mid = Height / 2;
            e.Graphics.FillPolygon(Brushes.White, new Point[] { new(arrow - 4, mid - 2), new(arrow + 4, mid - 2), new(arrow, mid + 3) });
            TextRenderer.DrawText(e.Graphics, SelectedItem?.ToString() ?? "—", Font, new Rectangle(4, 0, Width - 26, Height), Color.White,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused) e.Graphics.DrawRectangle(Pens.LightSkyBlue, 0, 0, Width - 1, Height - 1);
        }
    }
    static ComboBox Choice() => new Picker { Width = 259, DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 390 };
    static Label Caption(string text, bool bold = false) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Cascadia Mono", bold ? 10 : 9, bold ? FontStyle.Bold : FontStyle.Regular),
        MaximumSize = new Size(258, 0),
        Margin = new(4, bold ? 12 : 5, 3, 4)
    };
    static FlowLayoutPanel Stack() => new()
    {
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = Padding.Empty
    };
    static Button ActionButton(string label, Action action)
    {
        var b = Button(label);
        b.Click += (_, _) => Try(action);
        return b;
    }
    static string ErrorDetail(Exception error)
    {
        var details = new List<string>();
        for (Exception? e = error; e != null; e = e.InnerException)
        {
            string message = e.Message.Replace("\0", "").Trim();
            if (message.Length == 0) message = e.TargetSite?.Name ?? "No additional details were supplied.";
            details.Add($"{e.GetType().Name} (0x{e.HResult:X8}) — {message}");
        }
        return string.Join(Environment.NewLine, details);
    }

    static void Try(Action action, string? exportTarget = null)
    {
        try { action(); }
        catch (Exception ex)
        {
            string message = ErrorDetail(ex);
            if (exportTarget != null)
            {
                message = $"Audio export failed for {exportTarget}\n\n{message}";
                try
                {
                    string log = Path.Combine(Path.GetTempPath(), $"BLRP-AudioExport-{Guid.NewGuid():N}.log");
                    File.WriteAllText(log, $"{DateTimeOffset.Now:O}\n{message}\n\n{ex}");
                    message += $"\n\nDiagnostic log\n{log}";
                }
                catch (Exception logError) { message += $"\n\nCould not write diagnostic log. {ErrorDetail(logError)}"; }
            }
            MessageBox.Show(message, "Audio Occlusion", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public MainForm(string? startFolder = null)
    {
        Text = "BLRP Tools   /   Audio Occlusion";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ClientSize = new(1320, 840);
        MinimumSize = new(990, 660);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12), ColumnCount = 2, RowCount = 4 };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new(SizeType.Absolute, 312));
        foreach (int n in new[] { 54, 46, 0, 36 }) layout.RowStyles.Add(n == 0 ? new(SizeType.Percent, 100) : new(SizeType.Absolute, n));
        Controls.Add(layout);
        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        var brand = Caption("BLRP  /  AUDIO", true);
        brand.Font = new("Cascadia Mono", 14, FontStyle.Bold);
        brand.Margin = new(4, 6, 20, 0);
        var openMap = Button("Open map folder");
        export.Click += (_, _) => Try(Publish, folder?.Root ?? "the selected interior");
        openMap.Click += async (_, _) => await OpenMap();
        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = !loading && e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files
            && Directory.Exists(files[0]) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += async (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files) await OpenMap(files[0]);
        };
        summary.Enabled = false;
        summary.Click += (_, _) => ShowFiles();
        var manual = Button("Manual files ▾");
        var menu = new ContextMenuStrip { BackColor = BlrpTheme.Input, ForeColor = Color.White, ShowImageMargin = false };
        menu.Items.Add("Open YTYP", null, (_, _) => Try(Open));
        menu.Items.Add("Add YBN", null, (_, _) => Try(CollisionFile));
        menu.Items.Add("Add YMAP", null, (_, _) => Try(Map));
        manual.Click += (_, _) => menu.Show(manual, new Point(0, manual.Height));
        manual.Disposed += (_, _) => menu.Dispose();
        header.Controls.AddRange([brand,
            openMap,
            manual,
            ActionButton("Load mix", LoadMix),
            ActionButton("Save mix", SaveMix),
            export]);
        layout.Controls.Add(header, 0, 0);
        layout.SetColumnSpan(header, 2);
        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        levels.Width = 156;
        levels.Margin = new(4, 7, 4, 0);
        cut.Margin = new(8, 9, 4, 0);
        tools.Controls.AddRange([ActionButton("−", () => Step(-1)),
            levels,
            ActionButton("+", () => Step(1)),
            orbit,
            ActionButton("Fit", view.Fit),
            summary,
            cut]);
        layout.Controls.Add(tools, 0, 1);
        layout.Controls.Add(view, 0, 2);
        status.MaximumSize = Size.Empty;
        status.AutoEllipsis = true;
        status.AutoSize = false;
        status.Dock = DockStyle.Fill;
        layout.Controls.Add(status, 0, 3);
        layout.SetColumnSpan(status, 2);
        var side = Stack();
        side.AutoSize = false;
        side.Dock = DockStyle.Fill;
        side.AutoScroll = true;
        side.Padding = new(10, 0, 0, 12);
        layout.Controls.Add(side, 1, 1);
        layout.SetRowSpan(side, 2);
        var heat = new CheckBox { AutoSize = true, Text = "Show estimated volume", Checked = true };
        side.Controls.AddRange([Caption("01   INTERIOR", true),
            interiors,
            Caption("Placement for export"),
            placements,
            ActionButton("BLRP preset · whole interior", ApplyPreset),
            Caption("02   SOUND PREVIEW", true),
            source,
            heat,
            Number("Source range (m)", Blueprint.NormalRange, 500, v => view.Range = v, 1),
            Number("Volume (%)", Blueprint.NormalVolume, 100, v => view.Volume = v),
            Caption("Blue → mint  ·  quiet → loud\n% at room marker  ·  estimated\nRing = free-field limit\nYellow = passes   Red = blocked"),
            Caption("03   EDIT AUDIO", true),
            selection,
            inspector]);
        BlrpTheme.Apply(this);
        manual.BackColor = BlrpTheme.Input;
        summary.BackColor = BlrpTheme.Input;
        side.BackColor = BlrpTheme.Card;
        heat.CheckedChanged += (_, _) => { view.Heat = heat.Checked; view.Invalidate(); };
        interiors.SelectedIndexChanged += async (_, _) => { if (!updating) await Switch(); };
        levels.SelectedIndexChanged += (_, _) => { if (levels.SelectedIndex >= 0) { view.Floor = levels.SelectedIndex; view.Invalidate(); } };
        selection.SelectedIndexChanged += (_, _) => { if (!updating) Inspect(); };
        orbit.Click += (_, _) =>
        {
            view.Orbit = !view.Orbit;
            orbit.Text = view.Orbit ? "2D plan" : "3D view";
            cut.Enabled = view.Orbit;
            view.Fit();
            Hint();
        };
        cut.CheckedChanged += (_, _) => { view.Cut = cut.Checked; view.Invalidate(); };
        view.Pick = i => selection.SelectedIndex = i;
        view.ScrollFloor = Step;
        view.Moved = () => { SourceLabel(); selection.SelectedIndex = view.Source; };
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && !selection.DroppedDown) { selection.SelectedIndex = view.Source; e.Handled = true; } };
        FormClosing += (_, e) => e.Cancel = !Discard();
        if (startFolder != null) Shown += async (_, _) => await OpenMap(startFolder);
    }

    void Hint() => status.Text = view.Orbit ?
        "Drag to orbit   •   Middle drag to pan   •   Wheel to zoom   •   Load a local YBN for solid geometry" :
        "Click to edit   •   Right-click to place sound   •   Drag to pan   •   Wheel for floors   •   Ctrl + wheel to zoom";

    void Step(int n)
    {
        if (levels.Items.Count > 0) levels.SelectedIndex = Math.Clamp(levels.SelectedIndex + n, 0, levels.Items.Count - 1);
    }

    Control Number(string label, int initial, int max, Action<int> edit, int min = 0)
    {
        var line = new FlowLayoutPanel { Width = 261, Height = 30, WrapContents = false, Margin = new(0, 1, 0, 0) };
        var l = Caption(label);
        l.AutoSize = false;
        l.Size = new(171, 22);
        var box = new NumericUpDown { Minimum = min, Maximum = max, Value = initial, Width = 75, TextAlign = HorizontalAlignment.Right };
        box.ValueChanged += (_, _) => { edit((int)box.Value); view.Invalidate(); };
        line.Controls.AddRange([l, box]);
        return line;
    }

    bool Discard() => Scene == null || saved == Scene.Mix.Json() ||
        MessageBox.Show("Discard unsaved audio changes?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    Interior Require() => Scene ?? throw new InvalidOperationException("Open a map folder first.");
    static string? Browse(string extension)
    {
        using var dialog = new OpenFileDialog { Filter = $"{extension.ToUpperInvariant()} files|*.{extension}" };
        return dialog.ShowDialog() == DialogResult.OK ? dialog.FileName : null;
    }
    void Open()
    {
        if (Browse("ytyp") is not string path || !Discard()) return;
        var next = StreamFolder.Single(path);
        UseFolder(next, 0, next.Items[0].Load());
    }
    async Task OpenMap(string? path = null)
    {
        if (loading) return;
        if (path == null)
        {
            using var dialog = new FolderBrowserDialog { Description = "Choose the map resource containing fxmanifest.lua and stream", UseDescriptionForTitle = true };
            if (dialog.ShowDialog() != DialogResult.OK) return;
            path = dialog.SelectedPath;
        }
        if (!Discard()) return;
        await LoadInterior(() => StreamFolder.Open(path), 0);
    }
    async Task Switch()
    {
        if (folder == null || loading || interiors.SelectedIndex < 0) return;
        var existing = folder;
        if (Discard()) await LoadInterior(() => existing, interiors.SelectedIndex);
        if (IsDisposed) return;
        updating = true;
        interiors.SelectedIndex = current;
        updating = false;
    }
    async Task LoadInterior(Func<StreamFolder> getFolder, int index)
    {
        loading = true;
        Controls[0].Enabled = false;
        UseWaitCursor = true;
        status.Text = "Reading interior definitions, placements and collision…";
        try
        {
            var next = await Task.Run(getFolder);
            if (IsDisposed) return;
            var loaded = await Task.Run(() => next.Load(index));
            if (!IsDisposed) UseFolder(next, index, loaded);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                status.Text = "Could not load interior.";
                MessageBox.Show(this, ErrorDetail(ex), "Audio Occlusion", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            loading = false;
            if (!IsDisposed) { Controls[0].Enabled = true; UseWaitCursor = false; }
        }
    }
    void UseFolder(StreamFolder next, int index, LoadedInterior loaded)
    {
        updating = true;
        if (folder != next)
        {
            folder = next;
            interiors.Items.Clear();
            interiors.Items.AddRange(folder.Items);
            Text = $"BLRP Audio Occlusion   /   {Path.GetFileName(next.Root)}";
        }
        interiors.SelectedIndex = index;
        updating = false;
        var files = next.Items[index];
        export.Text = next.Map != null ? "Export to map" : "Export FiveM…";
        fileNotes = loaded.Warnings.Concat(next.Warnings).ToArray();
        summary.Enabled = true;
        summary.Text = fileNotes.Length == 0 ? "Files" : $"Files ({fileNotes.Length})";
        bounds = files.Bounds;
        ActivateScene(loaded.Scene, loaded.Mesh);
        placements.Items.AddRange(files.Placements);
        if (placements.Items.Count > 0) placements.SelectedIndex = 0;
        status.Text = $"Interiors  {next.Items.Length}   •   Placements  {placements.Items.Count}   •   Triangles  {loaded.Mesh?.Triangles.Count ?? 0:N0}   •   " +
            (fileNotes.Length > 0 ? fileNotes[0] : loaded.MixStatus == MixLoad.Current ? "Saved map mix loaded." : "Click a portal to set reach and direction.");
    }
    void ShowFiles()
    {
        if (folder == null || current < 0) return;
        var lines = new List<string> { folder.Root, "", folder.Items[current].Name, $"Archetype  0x{Require().Hash:X8}", "" };
        lines.AddRange(bounds);
        lines.AddRange(placements.Items.Cast<Placement>().Select(p => $"{p.Map}  →  {p.Proxy}.ymt"));
        lines.AddRange(fileNotes.Take(12));
        if (fileNotes.Length > 12) lines.Add($"{fileNotes.Length - 12} more issues.");
        MessageBox.Show(this, string.Join(Environment.NewLine, lines), "Stream files");
    }
    void ActivateScene(Interior s, Collision? mesh = null)
    {
        current = interiors.SelectedIndex;
        view.Scene = s;
        view.Mesh = mesh;
        saved = s.Mix.Json();
        placements.Items.Clear();
        levels.Items.Clear();
        selection.Items.Clear();
        for (int i = 0; i < s.Levels.Length; i++) levels.Items.Add($"L{i + 1}   {s.Levels[i]:F2} m");
        // Open on the busiest fitted floor, even when the lowest YTYP box
        // spans the entire structure or starts well below the walkable area.
        levels.SelectedIndex = Enumerable.Range(0, s.Levels.Length)
            .MaxBy(f => s.Shapes.Keys.Count(i => s.ShapeAt(i, f) != null));
        string RoomName(uint i) => i == 0 ? "Outside" : s.Rooms[i].RoomName;
        for (int i = 0; i < s.Rooms.Length; i++) selection.Items.Add($"R{i}  {RoomName((uint)i)}");
        for (int i = 0; i < s.Portals.Length; i++)
        {
            var p = s.Portals[i].Data;
            selection.Items.Add($"P{i}  {RoomName(p.roomFrom)} / {RoomName(p.roomTo)}");
        }
        view.Source = Enumerable.Range(1, s.Rooms.Length - 1).Where(i => s.Visible(i, view.Floor))
            .OrderByDescending(i => s.Shapes.ContainsKey(i)).FirstOrDefault(1);
        selection.SelectedIndex = view.Source;
        view.Emitter = s.ShapeAt(view.Source, view.Floor)?.Center ?? s.Anchor(view.Source);
        SourceLabel();
        Hint();
        view.Fit();
    }
    void SourceLabel() => source.Text = view.Source == 0 ? "Source   Outside" : $"Source   R{view.Source}  {Require().Rooms[view.Source].RoomName}";
    void CollisionFile()
    {
        Require();
        if (Browse("ybn") is not string path) return;
        view.Mesh = Collision.Read(path);
        bounds = [path];
        var s = Require();
        s.SetFloors(view.Mesh);
        view.Floor = s.FloorOf(view.Source);
        levels.Items.Clear();
        for (int i = 0; i < s.Levels.Length; i++) levels.Items.Add($"L{i + 1}   {s.Levels[i]:F2} m");
        levels.SelectedIndex = s.FloorOf(view.Source);
        view.Emitter = s.Anchor(view.Source);
        view.Invalidate();
        status.Text = $"{Path.GetFileName(path)}   •   {view.Mesh.Triangles.Count:N0} triangles   •   {s.Shapes.Count}/{s.Rooms.Length - 1} room footprints   •   {view.Mesh.Issues.Count} unsupported shapes";
    }
    void Map()
    {
        var scene = Require();
        if (Browse("ymap") is not string path) return;
        var items = scene.Placements(path);
        placements.Items.Clear();
        placements.Items.AddRange(items);
        placements.SelectedIndex = 0;
    }
    void SaveMix()
    {
        var s = Require();
        using var dialog = new SaveFileDialog { FileName = $"{MapResource.FriendlyName(s)}.mix.json", Filter = "Audio mix|*.json" };
        if (dialog.ShowDialog() != DialogResult.OK) return;
        File.WriteAllText(dialog.FileName, s.Mix.Json());
        saved = s.Mix.Json();
        status.Text = "Saved " + dialog.FileName;
    }
    void ApplyPreset()
    {
        var scene = Require();
        if (!Discard()) return;
        BlrpPreset.Apply(scene, folder);
        Inspect();
        var links = scene.Edges.Select(e => e.Id).Distinct().Select(i => scene.Mix.Links[i]).ToArray();
        var items = links.SelectMany(l => l.Objects).ToArray();
        status.Text = $"BLRP preset applied to {links.Length} portals · {items.Count(o => o.Door)} door and " +
            $"{items.Count(o => o.Glass)} glass attachments. Review flags before export.";
    }
    void LoadMix()
    {
        var s = Require();
        if (Browse("json") is not string path || !Discard()) return;
        s.Restore(File.ReadAllText(path));
        saved = s.Mix.Json();
        Inspect();
        status.Text = "Loaded " + path;
    }
    void Publish()
    {
        var s = Require();
        if (placements.SelectedItem is not Placement placement)
            throw new InvalidOperationException("Add the YMAP containing this MLO placement before export.");
        string sourcePath;
        if (folder?.Map is MapResource resource)
        {
            if (folder.Items[current].Definition is string definition)
            {
                using var input = File.OpenRead(definition);
                if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)) != s.Mix.Fingerprint)
                    throw new IOException("The YTYP has changed since opening. Save your mix separately and reopen the map.");
            }
            resource.Install(s, placement);
            sourcePath = resource.Source(s);
            status.Text = $"Exported to {Path.GetFileName(resource.Root)}   •   {placement.Proxy}.ymt, DAT151, mix and manifest verified.";
        }
        else
        {
            using var dialog = new FolderBrowserDialog { Description = "Select an empty FiveM resource folder", UseDescriptionForTitle = true };
            if (dialog.ShowDialog() != DialogResult.OK) return;
            Export.Write(s, placement, dialog.SelectedPath);
            sourcePath = Path.Combine(dialog.SelectedPath, "source");
            status.Text = $"Verified {placement.Proxy}.ymt + DAT151   •   Check for existing audio overrides before deployment.";
        }
        saved = s.Mix.Json();
        var notes = s.ExportNotes();
        if (notes.Length > 0) MessageBox.Show(this, string.Join("\n", notes.Take(6)) + $"\n\nSee {Path.Combine(sourcePath, "audio-notes.txt")} for all details.", "Exported with audio limitations", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
    void Inspect()
    {
        int id = selection.SelectedIndex;
        if (Scene is not Interior s || id < 0) return;
        view.ClosePopup();
        view.Selection = id;
        view.Invalidate();
        inspector.SuspendLayout();
        while (inspector.Controls.Count > 0) inspector.Controls[0].Dispose();
        void Add(params Control[] controls) => inspector.Controls.AddRange(controls);
        var routesSummary = Caption("");
        void ShowRoutes()
        {
            int inbound = s.Edges.Count(e => e.From == 0 && s.Allows(e));
            int outbound = s.Edges.Count(e => e.To == 0 && s.Allows(e));
            routesSummary.Text = $"Exterior paths   {inbound} in / {outbound} out" +
                (s.Rooms.Length == 2 ? "\nOne room across all levels." : "");
        }
        ShowRoutes();
        Add(routesSummary);
        if (id < s.Rooms.Length)
        {
            var r = s.Mix.Rooms[id];
            if (id > 0) Add(ActionButton("Place source here", () =>
            {
                view.Source = id;
                view.Emitter = s.Anchor(id);
                levels.SelectedIndex = s.FloorOf(id);
                SourceLabel();
                view.Invalidate();
            }));
            else Add(Caption("Outside / limbo"));
            Add(Number("Damping (%)", r.Damping, 100, v => r.Damping = v), Number("Unmarked loss (%)", r.Unmarked, 100, v => r.Unmarked = v),
                Number("Fade start (m)", r.Distance, 500, v => r.Distance = v), Number("Fade length (m)", r.Fade, 500, v => r.Fade = v),
                Caption("Unmarked loss applies to openings without attached objects."));
        }
        else
        {
            int k = id - s.Rooms.Length;
            var link = s.Mix.Links[k];
            if (!s.Edges.Any(e => e.Id == k)) Add(Caption("Excluded by portal flags or same-room connection."));
            else
            {
                var edges = s.Edges.Where(e => e.Id == k).ToArray();
                var routes = Caption("", true);
                var detail = Caption("");
                Add(routes, detail, Caption("Yellow shows the slider scale. FiveM can carry sound beyond it."));
                var models = new List<(Attachment Item, Label Label, string Name)>();
                if (link.Objects.Length > 0)
                {
                    Add(Caption("Attached models", true), Caption("Door and Glass apply only to these models."));
                    foreach (var item in link.Objects)
                    {
                        var label = Caption("");
                        models.Add((item, label, folder?.ModelNames.GetValueOrDefault(item.Model) ?? $"0x{item.Model:X8}"));
                        Add(label);
                    }
                }
                void UpdateZone()
                {
                    foreach (var (item, label, name) in models)
                        label.Text = $"{name}\n{item.Loss}% loss{(item.Door ? " · Door" : "")}{(item.Glass ? " · Glass" : "")}";
                    ShowRoutes();
                    string Side(int room) => room == 0 ? "Outside" : $"R{room}";
                    routes.Text = string.Join("\n", edges.Select(e => $"{Side(e.From)} → {Side(e.To)}   {(s.Reach(e) > 0 ? $"{s.Reach(e):0.#} m" : "Blocked")}"));
                    var active = edges.Where(s.Allows).ToArray();
                    detail.Text = active.Length == 0 ? "Both directions removed from the audio paths." :
                        link.Objects.Length > 0 ? $"Native max occlusion  {s.Loss(active[0])}%\nSlider edits all attached models." :
                        (active.Any(e => s.SharedLoss(e.From) == null) ? "Different empty opening ranges. Export keeps the shared room loss." :
                        "Empty openings share each room’s native loss.") + "\nNo model for a native glass flag.";
                    view.Invalidate();
                }
                if (!view.Orbit || view.Cut)
                {
                    float z = s.Portals[k].Center.Z;
                    var candidates = Enumerable.Range(0, s.Levels.Length).Where(f => edges.Any(e => s.Visible(e.From, f))).ToArray();
                    if (candidates.Length > 0 && (!candidates.Contains(view.Floor) || Math.Abs(s.Levels[view.Floor] + 1.35f - z) > 3.5f))
                        levels.SelectedIndex = candidates.MinBy(f => Math.Abs(s.Levels[f] + 1.35f - z));
                }
                view.ShowPopup(new PortalPopup(s, k, Choice(), UpdateZone, view.FitZone, () => selection.SelectedIndex = view.Source), k);
                UpdateZone();
            }
        }
        BlrpTheme.Apply(inspector.Controls);
        inspector.ResumeLayout(true);
    }

}
