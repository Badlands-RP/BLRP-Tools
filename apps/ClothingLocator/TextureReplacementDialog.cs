namespace BLRP.ClothingLocator;

internal sealed class TextureReplacementDialog : Form
{
    private readonly TextureReplacementPlan _plan;
    private readonly ListBox _variants = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly Label _mapping = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _apply = new() { Text = "Apply replacements", AutoSize = true, Enabled = false };
    private readonly Button _editMappings = new() { Text = "Edit mappings...", AutoSize = true, DialogResult = DialogResult.Retry, Enabled = false };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
    private static readonly LodPreviewView InitialView = new(-.25f, .12f, 1f);
    private readonly LodMeshPreview[] _previews = Enumerable.Range(0, 4).Select(index => new LodMeshPreview
    {
        Dock = DockStyle.Fill,
        Margin = new Padding(4),
        DefaultView = InitialView with { Yaw = InitialView.Yaw + (index >= 2 ? MathF.PI : 0) }
    }).ToArray();
    private readonly Label _zoom = new() { AutoSize = true, Margin = new Padding(8, 7, 8, 0) };
    private readonly bool[] _ready;
    private readonly string?[] _errors;
    private LodPreviewView _view = InitialView;
    private bool _rendering;
    private bool _cancelRequested;
    private bool _closing;
    private bool _updatingList;
    private int _selectionVersion;
    private readonly SemaphoreSlim _selectionLoad = new(1);
    private sealed record ScenePair(LodPreviewScene Before, LodPreviewScene After);

    public TextureReplacementDialog(TextureReplacementPlan plan, string target)
    {
        _plan = plan;
        _ready = new bool[plan.Textures.Count];
        _errors = new string?[plan.Textures.Count];
        Text = "Review texture replacements";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimumSize = new Size(860, 650);
        ClientSize = new Size(1160, 840);
        BackColor = Color.FromArgb(16, 16, 34);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 6 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        var heading = new Label
        {
            Dock = DockStyle.Fill, Text = $"{plan.Textures.Count} texture replacement(s)\n{target}",
            ForeColor = Color.FromArgb(135, 206, 235), AutoEllipsis = true, Font = new Font(Font, FontStyle.Bold)
        };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);
        var compatibilityRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        compatibilityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        compatibilityRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        TextureUvCheck uv = plan.Compatibility.Uv;
        var uvStatus = new Label
        {
            Text = uv.Summary + (uv.SourceModelPath != null ? $"\nSource: {Path.GetFileName(uv.SourceModelPath)}" : ""),
            ForeColor = uv.RequiresReview ? Color.Gold : uv.Status == TextureUvStatus.Match ? Color.LightGreen : Color.Silver,
            Font = new Font(Font, uv.RequiresReview ? FontStyle.Bold : FontStyle.Regular), Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
        };
        var details = new Button { Text = "Details...", Dock = DockStyle.Fill };
        details.Click += (_, _) => ShowCompatibilityDetails();
        compatibilityRow.Controls.Add(uvStatus, 0, 0);
        compatibilityRow.Controls.Add(details, 1, 0);
        layout.Controls.Add(compatibilityRow, 0, 1);
        layout.SetColumnSpan(compatibilityRow, 2);
        layout.Controls.Add(new Label { Text = "Installed variants\nSelect each to compare", Dock = DockStyle.Fill }, 0, 2);
        layout.Controls.Add(_mapping, 1, 2);
        _variants.BackColor = Color.FromArgb(40, 40, 80);
        _variants.ForeColor = Color.White;
        for (int i = 0; i < plan.Textures.Count; i++) _variants.Items.Add(VariantLabel(i));
        var viewTools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        viewTools.Controls.Add(new Label { Text = "Click to enlarge · Drag to turn · Right-drag to move · Scroll to zoom", AutoSize = true, Margin = new Padding(4, 7, 8, 0) });
        var zoomOut = new Button { Text = "−", AutoSize = true, AccessibleName = "Zoom out" };
        var zoomIn = new Button { Text = "+", AutoSize = true, AccessibleName = "Zoom in" };
        var reset = new Button { Text = "Reset view", AutoSize = true };
        zoomOut.Click += (_, _) => ApplyView(_view with { Zoom = Math.Max(.25f, _view.Zoom * .8f) });
        zoomIn.Click += (_, _) => ApplyView(_view with { Zoom = Math.Min(4f, _view.Zoom * 1.25f) });
        reset.Click += (_, _) => ApplyView(InitialView);
        viewTools.Controls.AddRange([zoomOut, _zoom, zoomIn, reset]);
        layout.Controls.Add(viewTools, 0, 3);
        layout.SetColumnSpan(viewTools, 2);
        layout.Controls.Add(_variants, 0, 4);
        var comparison = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Margin = Padding.Empty };
        comparison.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        comparison.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        comparison.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        comparison.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        comparison.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        comparison.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        string[] names = ["Before · front", "After · front", "Before · back", "After · back"];
        for (int i = 0; i < _previews.Length; i++)
        {
            comparison.Controls.Add(new Label { Text = names[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, i % 2, 2 * (i / 2));
            LodMeshPreview preview = _previews[i];
            int index = i;
            comparison.Controls.Add(preview, i % 2, 2 * (i / 2) + 1);
            preview.AccessibleName = names[i];
            preview.ForeColor = Color.White;
            preview.MouseEnter += (_, _) => preview.Focus();
            preview.ViewChanged += view => ApplyView(view with { Yaw = view.Yaw - (index >= 2 ? MathF.PI : 0) }, index);
            EnableExpandedPreview(preview, names[i]);
        }
        layout.Controls.Add(comparison, 1, 4);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_status, 0, 0);
        var actions = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Dock = DockStyle.Fill };
        actions.Controls.AddRange([_cancel, _apply, _editMappings]);
        footer.Controls.Add(actions, 1, 0);
        layout.Controls.Add(footer, 0, 5);
        layout.SetColumnSpan(footer, 2);
        Controls.Add(layout);
        CancelButton = _cancel;
        _apply.Click += (_, _) => ConfirmApply();
        _variants.SelectedIndexChanged += async (_, _) => { if (!_updatingList) await ShowSelectionAsync(); };
        ApplyView(InitialView);
        _variants.SelectedIndex = 0;
        Shown += async (_, _) => await RenderAllAsync();
        FormClosing += (_, e) =>
        {
            _closing = true;
            if (!_rendering) return;
            // Let the current background render release its bitmaps before closing.
            _cancelRequested = true;
            _status.Text = "Cancelling previews...";
            e.Cancel = true;
            DialogResult = DialogResult.None;
        };
    }

    private string VariantLabel(int index)
    {
        var texture = _plan.Textures[index];
        string name = Path.GetFileName(texture.TargetPath).Split('^')[^1];
        string check = texture.NameCheck.Uncertain ? "  [check name]" : "";
        if (texture.MissingMipmaps) check += "  [no mipmaps]";
        return name + check + (_errors[index] != null ? "  [preview failed]" : _ready[index] ? "  [ready]" : "");
    }

    private void EnableExpandedPreview(LodMeshPreview preview, string title)
    {
        Point? pressed = null;
        bool dragged = false;
        preview.Cursor = Cursors.Hand;
        preview.MouseDown += (_, e) =>
        {
            pressed = e.Button == MouseButtons.Left ? e.Location : null;
            dragged = false;
        };
        preview.MouseMove += (_, e) =>
        {
            if (pressed is Point start && e.Button == MouseButtons.Left &&
                (Math.Abs(e.X - start.X) > SystemInformation.DragSize.Width / 2 || Math.Abs(e.Y - start.Y) > SystemInformation.DragSize.Height / 2))
                dragged = true;
        };
        preview.MouseUp += (_, e) =>
        {
            bool clicked = e.Button == MouseButtons.Left && pressed.HasValue && !dragged && preview.ClientRectangle.Contains(e.Location);
            pressed = null;
            if (clicked) ShowExpandedPreview(preview, title);
        };
        preview.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = e.SuppressKeyPress = true;
            ShowExpandedPreview(preview, title);
        };
    }

    private void ShowExpandedPreview(LodMeshPreview source, string title)
    {
        if (source.Scene is not { } scene) return;
        int selected = _variants.SelectedIndex;
        string name = selected >= 0 ? Path.GetFileName(_plan.Textures[selected].TargetPath).Split('^')[^1] : "Texture";
        using var dialog = new Form
        {
            Text = $"{title} — {name}", StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(580, 480), ClientSize = new Size(900, 720),
            BackColor = Color.FromArgb(16, 16, 34), ForeColor = Color.White, Font = Font,
            ShowInTaskbar = false, Icon = Icon
        };
        Rectangle screen = Screen.FromControl(this).WorkingArea;
        dialog.ClientSize = new Size(Math.Min(dialog.ClientSize.Width, Math.Max(540, screen.Width - 80)),
            Math.Min(dialog.ClientSize.Height, Math.Max(440, screen.Height - 100)));
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        var preview = new LodMeshPreview { Dock = DockStyle.Fill, ForeColor = Color.White, DefaultView = source.DefaultView, AccessibleName = title };
        layout.Controls.Add(preview, 0, 0);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        footer.Controls.Add(new Label { Text = "Drag to turn · Right-drag to move · Scroll to zoom", AutoSize = true, Margin = new Padding(3, 11, 8, 0) });
        var reset = new Button { Text = "Reset view", AutoSize = true };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        reset.Click += (_, _) => preview.SetView(preview.DefaultView);
        footer.Controls.AddRange([reset, close]);
        layout.Controls.Add(footer, 0, 1);
        dialog.Controls.Add(layout);
        dialog.CancelButton = close;
        dialog.Shown += (_, _) => { preview.SetView(source.View); preview.SetScene(scene); preview.Focus(); };
        dialog.ShowDialog(this);
    }

    private void ApplyView(LodPreviewView view, int changedIndex = -1)
    {
        _view = view;
        _zoom.Text = $"{view.Zoom:P0}";
        for (int i = 0; i < _previews.Length; i++)
        {
            if (i != changedIndex)
                _previews[i].SetView(view with { Yaw = view.Yaw + (i >= 2 ? MathF.PI : 0) });
        }
    }

    private void UpdateMapping(int index)
    {
        TextureReplacement texture = _plan.Textures[index];
        TextureNameCheck name = texture.NameCheck;
        _mapping.Text = $"Current: {Path.GetFileName(texture.TargetPath).Split('^')[^1]}\n" +
            $"New: {Path.GetFileName(texture.SourcePath).Split('^')[^1]}\n" + name.Summary +
            (name.SamePixels ? " Same artwork as current." : "") +
            (_errors[index] is { } error ? $"\nPreview failed: {error}" : "");
        _mapping.ForeColor = name.Uncertain || _errors[index] != null ? Color.Gold : Color.White;
    }

    private async Task ShowSelectionAsync()
    {
        int index = _variants.SelectedIndex;
        if (index < 0) return;
        int selectionVersion = ++_selectionVersion;
        UpdateMapping(index);
        foreach (LodMeshPreview preview in _previews) preview.Clear();
        if (!_ready[index] || _errors[index] != null) return;
        await _selectionLoad.WaitAsync();
        try
        {
            if (_closing || IsDisposed || selectionVersion != _selectionVersion) return;
            ScenePair pair = await Task.Run(() => LoadPair(_plan.Model, _plan.Textures[index]));
            if (_closing || IsDisposed || selectionVersion != _selectionVersion) return;
            DisplayPair(pair);
        }
        catch (Exception error)
        {
            if (_closing || IsDisposed || selectionVersion != _selectionVersion) return;
            foreach (LodMeshPreview preview in _previews) preview.Clear();
            _errors[index] = error.Message;
            UpdateVariantLabel(index);
            UpdateMapping(index);
            if (!_rendering) UpdateReadyStatus();
        }
        finally { _selectionLoad.Release(); }
    }

    private void DisplayPair(ScenePair pair)
    {
        for (int i = 0; i < _previews.Length; i++)
            _previews[i].SetScene(i % 2 == 0 ? pair.Before : pair.After);
    }

    private void UpdateVariantLabel(int index)
    {
        int selected = _variants.SelectedIndex;
        _updatingList = true;
        try
        {
            _variants.Items[index] = VariantLabel(index);
            _variants.SelectedIndex = selected;
        }
        finally { _updatingList = false; }
    }

    private async Task RenderAllAsync()
    {
        _rendering = true;
        for (int index = 0; index < _plan.Textures.Count && !_cancelRequested; index++)
        {
            _status.Text = $"Rendering {index + 1} of {_plan.Textures.Count}...";
            TextureReplacement texture = _plan.Textures[index];
            try
            {
                ScenePair pair = await Task.Run(() => LoadPair(_plan.Model, texture, validateRender: true));
                _ready[index] = true;
                if (!_closing && _variants.SelectedIndex == index) DisplayPair(pair);
            }
            catch (Exception error) { _errors[index] = error.Message; }
            UpdateVariantLabel(index);
            if (_variants.SelectedIndex == index) UpdateMapping(index);
        }
        _rendering = false;
        if (_cancelRequested) { DialogResult = DialogResult.Cancel; Close(); return; }
        UpdateReadyStatus();
        _apply.Enabled = _editMappings.Enabled = true;
    }

    private void UpdateReadyStatus()
    {
        int failed = _errors.Count(error => error != null);
        _status.Text = failed == 0
            ? "Previews ready. Review each variant, then apply the batch."
            : $"{failed} preview(s) failed. Select the affected variants for details.";
    }

    private static ScenePair LoadPair(byte[] model, TextureReplacement texture, bool validateRender = false)
    {
        LodPreviewScene before = LodPreviewScene.Load(model, ClothingPreviewLod.High, texture.Original, strict: true);
        LodPreviewScene after = LodPreviewScene.Load(model, ClothingPreviewLod.High, texture.Replacement, strict: true);
        if (validateRender)
        {
            // Verify every comparison up front, but retain only the selected variant's scenes and frames.
            foreach (float yaw in new[] { InitialView.Yaw, InitialView.Yaw + MathF.PI })
            {
                using Bitmap beforeImage = before.Render(256, 256, yaw, InitialView.Pitch, 1f);
                using Bitmap afterImage = after.Render(256, 256, yaw, InitialView.Pitch, 1f);
            }
        }
        return new ScenePair(before, after);
    }

    private void ShowCompatibilityDetails()
    {
        TextureCompatibilityCheck check = _plan.Compatibility;
        string text = "";
        bool warning = check.Uv.RequiresReview;
        if (_variants.SelectedIndex is int index && index >= 0)
        {
            TextureReplacement texture = _plan.Textures[index];
            text = $"{Path.GetFileName(texture.TargetPath).Split('^')[^1]}\n{texture.NameCheck.Details}\n\n";
            if (texture.MissingMipmaps)
                text += "Missing mipmaps. This texture may shimmer as the camera moves. Export it with mipmaps enabled.\n\n";
            warning |= texture.NameCheck.Uncertain || texture.MissingMipmaps;
        }
        text += $"{check.Uv.Summary}\n{check.Uv.Details}";
        if (check.Uv.SourceModelPath != null) text += $"\nSource model: {Path.GetFileName(check.Uv.SourceModelPath)}";
        MessageBox.Show(this, text, "Texture details", MessageBoxButtons.OK,
            warning ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private void ConfirmApply()
    {
        int failed = _errors.Count(error => error != null);
        string warning = failed == 0 ? "" : $"\n\n{failed} preview(s) failed. Check the affected textures.";
        int missingMipmaps = _plan.Textures.Count(texture => texture.MissingMipmaps);
        if (missingMipmaps > 0)
            warning += $"\n\nMissing mipmaps on {missingMipmaps} of {_plan.Textures.Count} replacements. These textures may shimmer as the camera moves. Export with mipmaps enabled to fix this.";
        int uncertain = _plan.Textures.Count(texture => texture.NameCheck.Uncertain);
        if (uncertain > 0) warning += $"\n\n{uncertain} texture(s) need their names checked.";
        if (_plan.Compatibility.Uv.Status == TextureUvStatus.Changed)
            warning += "\n\nThe texture layout is different. The design may look wrong on the current model. Do you still want to replace the textures?";
        else if (_plan.Compatibility.Uv.Status == TextureUvStatus.Unverified)
            warning += "\n\nThe layout could not be fully checked. Make sure the design looks right in the preview.";
        if (MessageBox.Show(this,
                $"Replace {_plan.Textures.Count} existing YTD(s) for the selected clothing item?\n\n" +
                "The original files will be backed up." + warning,
                Text, MessageBoxButtons.OKCancel, warning.Length > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
            DialogResult = DialogResult.OK;
    }

}
