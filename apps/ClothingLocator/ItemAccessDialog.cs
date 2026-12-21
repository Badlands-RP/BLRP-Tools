namespace BLRP.ClothingLocator;

internal sealed class ItemAccessDialog : Form
{
    private readonly ClothingEntry _item;
    private readonly ClothingAccessSnapshot _snapshot;
    private readonly IReadOnlyList<RegisteredClothingTexture> _textures;
    private readonly IReadOnlyList<string> _groups;
    private readonly Dictionary<int, ClothingAccessRule> _rules;
    private ClothingAccessRule? _whole;
    private readonly DataGridView _grid = new();
    private readonly LodMeshPreview _preview = new() { Dock = DockStyle.Fill, ForeColor = Color.White, AccessibleName = "Selected texture model preview" };
    private readonly Label _wholeStatus = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label _previewStatus = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _wholeGroups = new() { Text = "Set whole groups...", AutoSize = true };
    private readonly Button _splitWhole = new() { Text = "Use per-texture access", AutoSize = true };
    private readonly Button _clearWhole = new() { Text = "Clear whole rule", AutoSize = true };
    private readonly Button _textureGroups = new() { Text = "Set selected groups...", AutoSize = true };
    private readonly Button _makePublic = new() { Text = "Make selected public", AutoSize = true };
    private readonly Button _save = new() { Text = "Save access rules", AutoSize = true };
    private readonly SemaphoreSlim _previewLoad = new(1);
    private int _previewVersion;
    private bool _closing;

    public ItemAccessDialog(ClothingEntry item, ClothingAccessSnapshot snapshot, IReadOnlyList<RegisteredClothingTexture> textures,
        IReadOnlyList<string> groups, string target)
    {
        _item = item;
        _snapshot = snapshot;
        _textures = textures;
        _groups = groups;
        _whole = snapshot.WholeRule;
        _rules = new(snapshot.TextureRules);
        Text = "Review and set item access";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(900, 580);
        ClientSize = new Size(1180, 720);
        BackColor = Color.FromArgb(16, 16, 34);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ShowInTaskbar = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 59));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 41));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        var heading = new Label { Text = target, Dock = DockStyle.Fill, ForeColor = Color.LightSkyBlue, Font = new Font(Font, FontStyle.Bold) };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);
        var wholeRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        wholeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        wholeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        wholeRow.Controls.Add(_wholeStatus, 0, 0);
        var wholeActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        wholeActions.Controls.AddRange([_clearWhole, _splitWhole, _wholeGroups]);
        wholeRow.Controls.Add(wholeActions, 1, 0);
        layout.Controls.Add(wholeRow, 0, 1);
        layout.SetColumnSpan(wholeRow, 2);

        ConfigureGrid();
        layout.Controls.Add(_grid, 0, 2);
        var viewer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        viewer.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        viewer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        viewer.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        viewer.Controls.Add(_previewStatus, 0, 0);
        viewer.Controls.Add(_preview, 0, 1);
        viewer.Controls.Add(new Label { Text = "Drag to rotate · Right-drag to pan · Scroll to zoom", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, 0, 2);
        _preview.MouseEnter += (_, _) => _preview.Focus();
        layout.Controls.Add(viewer, 1, 2);
        var textureActions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        textureActions.Controls.AddRange([_textureGroups, _makePublic]);
        layout.Controls.Add(textureActions, 0, 3);
        layout.SetColumnSpan(textureActions, 2);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_status, 0, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        actions.Controls.AddRange([cancel, _save]);
        footer.Controls.Add(actions, 1, 0);
        layout.Controls.Add(footer, 0, 4);
        layout.SetColumnSpan(footer, 2);
        Controls.Add(layout);
        foreach (Button button in new[] { _wholeGroups, _splitWhole, _clearWhole, _textureGroups, _makePublic, _save, cancel })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = Color.FromArgb(40, 40, 80);
            button.ForeColor = Color.White;
            button.FlatAppearance.BorderColor = Color.FromArgb(100, 149, 237);
        }
        _save.BackColor = Color.FromArgb(39, 82, 151);
        CancelButton = cancel;
        _wholeGroups.Click += (_, _) => SetWholeGroups();
        _splitWhole.Click += (_, _) => SplitWholeRule();
        _clearWhole.Click += (_, _) => { _whole = null; RefreshRules(); };
        _textureGroups.Click += (_, _) => SetTextureGroups();
        _makePublic.Click += (_, _) => { foreach (int index in SelectedIndexes()) _rules.Remove(index); RefreshRules(); };
        _save.Click += (_, _) => DialogResult = DialogResult.OK;
        _grid.SelectionChanged += (_, _) => UpdateActions();
        _grid.CurrentCellChanged += async (_, _) => await ShowPreviewAsync();
        Shown += async (_, _) => await ShowPreviewAsync();
        FormClosing += (_, _) => _closing = true;
        RefreshRules();
    }

    public ClothingAccessRule? WholeRule => _whole;
    public IReadOnlyDictionary<int, ClothingAccessRule> TextureRules => _rules;
    public int ChangedTextureCount => _rules.Keys.Union(_snapshot.TextureRules.Keys).Count(index =>
        _rules.GetValueOrDefault(index) != _snapshot.TextureRules.GetValueOrDefault(index));

    private void ConfigureGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.BackgroundColor = Color.FromArgb(20, 20, 40);
        _grid.GridColor = Color.FromArgb(55, 70, 115);
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(30, 35, 70);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.LightSkyBlue;
        _grid.DefaultCellStyle.BackColor = Color.FromArgb(24, 24, 50);
        _grid.DefaultCellStyle.ForeColor = Color.White;
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(58, 88, 155);
        _grid.DefaultCellStyle.SelectionForeColor = Color.White;
        _grid.RowHeadersVisible = false;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = true;
        _grid.RowTemplate.Height = 30;
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Texture #", Width = 88, SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Installed YTD", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 54, SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Who can wear it?", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 46, SortMode = DataGridViewColumnSortMode.NotSortable });
        foreach (var texture in _textures)
        {
            string name = Path.GetFileName(texture.Path).Split('^')[^1];
            int row = _grid.Rows.Add($"{texture.Index} ({(char)('a' + texture.Index)})", name, "");
            _grid.Rows[row].Tag = texture;
            _grid.Rows[row].Cells[1].ToolTipText = File.Exists(texture.Path) ? texture.Path : "Missing registered YTD: " + texture.Path;
            if (!File.Exists(texture.Path)) _grid.Rows[row].Cells[1].Value += " [missing]";
        }
        foreach (int index in _rules.Keys.Except(_textures.Select(texture => texture.Index)).Order())
        {
            int row = _grid.Rows.Add(index.ToString(), "Unregistered texture", "");
            _grid.Rows[row].Tag = index;
        }
    }

    private int[] SelectedIndexes() => _grid.SelectedRows.Cast<DataGridViewRow>()
        .Select(row => row.Tag).OfType<RegisteredClothingTexture>().Select(texture => texture.Index).Order().ToArray();

    private void RefreshRules()
    {
        _wholeStatus.Text = _whole == null
            ? "Whole item: individual texture access (unassigned variants are public)."
            : $"Whole item: {_whole.Display} · inherited by all variants.";
        if (_whole != _snapshot.WholeRule) _wholeStatus.Text += " *";
        foreach (DataGridViewRow row in _grid.Rows)
        {
            int index = row.Tag is RegisteredClothingTexture texture ? texture.Index : (int)row.Tag!;
            ClothingAccessRule? rule = _whole ?? _rules.GetValueOrDefault(index);
            bool changed = rule != (_snapshot.WholeRule ?? _snapshot.TextureRules.GetValueOrDefault(index));
            string scope = _whole != null ? "Inherited: " : "";
            row.Cells[2].Value = scope + (rule?.Display ?? "Everyone (public)") + (changed ? " *" : "");
            row.Cells[2].ToolTipText = row.Cells[2].Value?.ToString();
            row.DefaultCellStyle.ForeColor = changed ? Color.LightSkyBlue : row.Tag is int ? Color.Silver : Color.White;
        }
        UpdateActions();
    }

    private void UpdateActions()
    {
        int[] selected = SelectedIndexes();
        bool editable = _whole == null && selected.Length > 0 && selected.Length == _grid.SelectedRows.Count;
        _textureGroups.Enabled = _makePublic.Enabled = editable;
        _splitWhole.Visible = _whole != null;
        _splitWhole.Enabled = _whole != null && _textures.Count > 0;
        _clearWhole.Visible = _whole != null;
        int changed = ChangedTextureCount;
        bool wholeChanged = _whole != _snapshot.WholeRule;
        _save.Enabled = changed > 0 || wholeChanged;
        _status.Text = _save.Enabled ? $"{changed} texture rule(s) changed{(wholeChanged ? " · whole-item rule changed" : "")} · Save to apply." :
            $"{_textures.Count} registered texture(s) · Select a row to inspect its preview and access.";
    }

    private void SetWholeGroups()
    {
        string? groups = BlacklistGroupPicker.Pick(this, _groups, _whole?.Group, "Whole-item access", "Select groups allowed to wear the whole item.");
        if (groups == null) return;
        if (_rules.Count > 0 && MessageBox.Show(this, $"Replace {_rules.Count} individual texture rule(s) with the whole-item rule '{groups}'?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        _rules.Clear();
        _whole = new ClothingAccessRule(groups);
        RefreshRules();
    }

    private void SplitWholeRule()
    {
        if (_whole == null || MessageBox.Show(this,
            "Copy the current whole-item rule to every registered texture so you can edit variants individually? Future texture imports will choose access separately.",
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        foreach (var texture in _textures) _rules[texture.Index] = _whole;
        _whole = null;
        RefreshRules();
    }

    private void SetTextureGroups()
    {
        int[] selected = SelectedIndexes();
        if (_whole != null || selected.Length == 0) return;
        string?[] current = selected.Select(index => _rules.GetValueOrDefault(index)?.Group).Distinct().ToArray();
        string? groups = BlacklistGroupPicker.Pick(this, _groups, current.Length == 1 ? current[0] : null,
            "Texture access", $"Select groups allowed to wear {(selected.Length == 1 ? $"texture #{selected[0]}" : $"the {selected.Length} selected textures")}.");
        if (groups == null) return;
        foreach (int index in selected) _rules[index] = new ClothingAccessRule(groups);
        RefreshRules();
    }

    private async Task ShowPreviewAsync()
    {
        int version = ++_previewVersion;
        _preview.Clear();
        var texture = _grid.CurrentRow?.Tag as RegisteredClothingTexture;
        if (texture == null || !File.Exists(texture.Path))
        {
            _previewStatus.Text = texture == null ? "Select a registered texture to preview." : $"Texture #{texture.Index} · registered YTD missing";
            return;
        }
        _previewStatus.Text = $"Texture #{texture.Index} · loading preview...";
        await _previewLoad.WaitAsync();
        try
        {
            if (_closing || IsDisposed || version != _previewVersion) return;
            LodPreviewScene scene = await Task.Run(() => LodPreviewScene.Load(File.ReadAllBytes(_item.FilePath), ClothingPreviewLod.High, File.ReadAllBytes(texture.Path), strict: true));
            if (_closing || IsDisposed || version != _previewVersion) return;
            _preview.SetScene(scene);
            _previewStatus.Text = $"Texture #{texture.Index} · {Path.GetFileName(texture.Path).Split('^')[^1]}";
        }
        catch (Exception error)
        {
            if (!_closing && !IsDisposed && version == _previewVersion) _previewStatus.Text = "Preview failed: " + error.Message;
        }
        finally { _previewLoad.Release(); }
    }
}
