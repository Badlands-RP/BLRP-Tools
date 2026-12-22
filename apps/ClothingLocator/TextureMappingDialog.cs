namespace BLRP.ClothingLocator;

internal sealed class TextureMappingDialog : Form
{
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
        EditMode = DataGridViewEditMode.EditOnEnter, EnableHeadersVisualStyles = false
    };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly TextBox _sourceModel = new() { Dock = DockStyle.Fill, ReadOnly = true, PlaceholderText = "Choose the model file supplied with the textures" };
    private string? _sourceModelPath;
    private readonly Button _review = new() { Text = "Review replacements...", AutoSize = true, Enabled = false };
    private sealed record TargetChoice(string Path, string Label);

    public TextureMappingDialog(string target, IReadOnlyList<string> variants,
        IReadOnlyList<(string? Target, string Source)> mappings, string? sourceModelPath = null)
    {
        Text = "Map edited textures to installed variants";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(720, 420);
        ClientSize = new Size(960, 660);
        BackColor = Color.FromArgb(16, 16, 34);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        ShowInTaskbar = false;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.Controls.Add(new Label { Text = target, Dock = DockStyle.Fill, ForeColor = Color.FromArgb(135, 206, 235), Font = new Font(Font, FontStyle.Bold) }, 0, 0);
        layout.Controls.Add(new Label { Text = "Check the suggested targets. Use any dropdown to change its mapping. Each edited file needs a unique installed target.", Dock = DockStyle.Fill }, 0, 1);

        var modelRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = Padding.Empty };
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135));
        modelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        modelRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        modelRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var sourceLabel = new Label { Text = "Model that came with the textures (optional, checks the layout)", Dock = DockStyle.Fill, ForeColor = Color.LightSkyBlue };
        modelRow.Controls.Add(sourceLabel, 0, 0);
        modelRow.SetColumnSpan(sourceLabel, 3);
        _sourceModel.BackColor = Color.FromArgb(40, 40, 80);
        _sourceModel.ForeColor = Color.White;
        modelRow.Controls.Add(_sourceModel, 0, 1);
        var browse = new Button { Text = "Choose YDD...", Dock = DockStyle.Fill };
        browse.Click += (_, _) =>
        {
            using var picker = new OpenFileDialog { Title = "Choose the YDD supplied with the edited textures", Filter = "Drawable dictionaries (*.ydd)|*.ydd",
                CheckFileExists = true, InitialDirectory = Path.GetDirectoryName(_sourceModelPath ?? mappings[0].Source) };
            if (picker.ShowDialog(this) == DialogResult.OK) SetSourceModel(picker.FileName);
        };
        var clear = new Button { Text = "Clear", Dock = DockStyle.Fill };
        clear.Click += (_, _) => SetSourceModel(null);
        modelRow.Controls.Add(browse, 1, 1);
        modelRow.Controls.Add(clear, 2, 1);
        layout.Controls.Add(modelRow, 0, 2);
        SetSourceModel(sourceModelPath);

        _grid.BackgroundColor = Color.FromArgb(20, 20, 40);
        _grid.GridColor = Color.FromArgb(55, 70, 115);
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(30, 35, 70);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(135, 206, 235);
        _grid.DefaultCellStyle.BackColor = Color.FromArgb(24, 24, 50);
        _grid.DefaultCellStyle.ForeColor = Color.White;
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(58, 88, 155);
        _grid.DefaultCellStyle.SelectionForeColor = Color.White;
        _grid.RowTemplate.Height = 30;
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Source", HeaderText = "Edited YTD", ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
        TargetChoice[] choices = [new("", "Select a target..."), .. variants.Select(path => new TargetChoice(path, Path.GetFileName(path).Split('^')[^1]))];
        _grid.Columns.Add(new DataGridViewComboBoxColumn
        {
            Name = "Target", HeaderText = "Replace installed YTD", DataSource = choices,
            ValueMember = nameof(TargetChoice.Path), DisplayMember = nameof(TargetChoice.Label),
            DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat,
            SortMode = DataGridViewColumnSortMode.NotSortable, DropDownWidth = 350
        });
        foreach (var mapping in mappings)
        {
            int index = _grid.Rows.Add(Path.GetFileName(mapping.Source), mapping.Target ?? "");
            _grid.Rows[index].Tag = mapping.Source;
            _grid.Rows[index].Cells[0].ToolTipText = mapping.Source;
        }
        layout.Controls.Add(_grid, 0, 3);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_status, 0, 0);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        actions.Controls.AddRange([cancel, _review]);
        footer.Controls.Add(actions, 1, 0);
        layout.Controls.Add(footer, 0, 4);
        Controls.Add(layout);
        CancelButton = cancel;
        _review.Click += (_, _) =>
        {
            _grid.EndEdit();
            ValidateMappings();
            if (_review.Enabled) DialogResult = DialogResult.OK;
        };
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += (_, _) => ValidateMappings();
        ValidateMappings();
    }

    public string? SourceModelPath => _sourceModelPath;

    private void SetSourceModel(string? path)
    {
        _sourceModelPath = path;
        _sourceModel.Text = path ?? "";
    }

    public IReadOnlyList<(string Target, string Source)> Mappings => _grid.Rows.Cast<DataGridViewRow>()
        .Select(row => ((string)row.Cells[1].Value!, (string)row.Tag!)).ToArray();

    internal static bool SelfTest()
    {
        string[] variants = [@"C:\fixture\task_diff_004_a_uni.ytd", @"C:\fixture\task_diff_004_b_uni.ytd"];
        string[] sources = [@"C:\edited\task_diff_001_a_uni.ytd", @"C:\edited\task_diff_001_b_uni.ytd"];
        using var form = new TextureMappingDialog("Fixture", variants, [(variants[0], sources[0]), (variants[1], sources[1])]);
        if (!form._review.Enabled) return false;
        form._grid.Rows[0].Cells[1].Value = variants[1];
        if (form._review.Enabled) return false;
        form._grid.Rows[1].Cells[1].Value = variants[0];
        if (!form._review.Enabled || !form.Mappings.SequenceEqual(new[] { (variants[1], sources[0]), (variants[0], sources[1]) })) return false;
        form._grid.Rows[0].Cells[1].Value = "";
        return !form._review.Enabled;
    }

    private void ValidateMappings()
    {
        var counts = Mappings.GroupBy(pair => pair.Target, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        int invalid = 0;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            string selected = (string)row.Cells[1].Value!;
            string error = selected.Length == 0 ? "Choose an existing target." :
                counts[selected] > 1 ? "This target is assigned to more than one source." :
                Path.GetFullPath((string)row.Tag!).Equals(Path.GetFullPath(selected), StringComparison.OrdinalIgnoreCase)
                    ? "Choose a separate edited file." : "";
            row.Cells[1].ErrorText = error;
            row.Cells[1].ToolTipText = error.Length > 0 ? error : selected;
            if (error.Length > 0) invalid++;
        }
        _review.Enabled = invalid == 0 && _grid.Rows.Count > 0;
        _status.Text = invalid == 0 ? $"{_grid.Rows.Count} mapping(s) ready for preview." : $"{invalid} mapping(s) need attention. Select a unique target for each.";
    }
}
