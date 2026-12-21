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
    private readonly PictureBox[] _pictures = Enumerable.Range(0, 4).Select(_ => new PictureBox
    {
        Dock = DockStyle.Fill,
        BackColor = Color.FromArgb(14, 14, 30),
        SizeMode = PictureBoxSizeMode.Zoom,
        Margin = new Padding(4)
    }).ToArray();
    private readonly Bitmap[][] _images;
    private readonly string?[] _errors;
    private bool _rendering;
    private bool _cancelRequested;

    public TextureReplacementDialog(TextureReplacementPlan plan, string target)
    {
        _plan = plan;
        _images = new Bitmap[plan.Textures.Count][];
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

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        var heading = new Label
        {
            Dock = DockStyle.Fill, Text = $"{plan.Textures.Count} texture replacement(s)\n{target}",
            ForeColor = Color.FromArgb(135, 206, 235), AutoEllipsis = true, Font = new Font(Font, FontStyle.Bold)
        };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);
        layout.Controls.Add(new Label { Text = "Installed variants\nSelect each to compare", Dock = DockStyle.Fill }, 0, 1);
        layout.Controls.Add(_mapping, 1, 1);
        _variants.BackColor = Color.FromArgb(40, 40, 80);
        _variants.ForeColor = Color.White;
        for (int i = 0; i < plan.Textures.Count; i++) _variants.Items.Add(VariantLabel(i));
        layout.Controls.Add(_variants, 0, 2);
        var comparison = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Margin = Padding.Empty };
        comparison.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        comparison.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        comparison.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        comparison.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        comparison.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        comparison.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        string[] names = ["Before · front", "After · front", "Before · back", "After · back"];
        for (int i = 0; i < _pictures.Length; i++)
        {
            comparison.Controls.Add(new Label { Text = names[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, i % 2, 2 * (i / 2));
            comparison.Controls.Add(_pictures[i], i % 2, 2 * (i / 2) + 1);
            _pictures[i].AccessibleName = names[i];
        }
        layout.Controls.Add(comparison, 1, 2);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_status, 0, 0);
        var actions = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Dock = DockStyle.Fill };
        actions.Controls.AddRange([_cancel, _apply, _editMappings]);
        footer.Controls.Add(actions, 1, 0);
        layout.Controls.Add(footer, 0, 3);
        layout.SetColumnSpan(footer, 2);
        Controls.Add(layout);
        CancelButton = _cancel;
        _apply.Click += (_, _) => ConfirmApply();
        _variants.SelectedIndexChanged += (_, _) => ShowSelection();
        _variants.SelectedIndex = 0;
        Shown += async (_, _) => await RenderAllAsync();
        FormClosing += (_, e) =>
        {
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
        return name + (_errors[index] != null ? "  [failed]" : _images[index] != null ? "  [ready]" : "");
    }

    private void ShowSelection()
    {
        int index = _variants.SelectedIndex;
        if (index < 0) return;
        TextureReplacement texture = _plan.Textures[index];
        _mapping.Text = $"Before: {Path.GetFileName(texture.TargetPath)}\nAfter: {Path.GetFileName(texture.SourcePath)}" +
            (_errors[index] is { } error ? $"\nPreview failed: {error}" : "");
        for (int i = 0; i < _pictures.Length; i++) _pictures[i].Image = _images[index]?[i];
    }

    private async Task RenderAllAsync()
    {
        _rendering = true;
        for (int index = 0; index < _plan.Textures.Count && !_cancelRequested; index++)
        {
            _status.Text = $"Rendering {index + 1} of {_plan.Textures.Count}...";
            TextureReplacement texture = _plan.Textures[index];
            try { _images[index] = await Task.Run(() => RenderPair(_plan.Model, texture)); }
            catch (Exception error) { _errors[index] = error.Message; }
            int selected = _variants.SelectedIndex;
            _variants.Items[index] = VariantLabel(index);
            _variants.SelectedIndex = selected;
            ShowSelection();
        }
        _rendering = false;
        if (_cancelRequested) { DialogResult = DialogResult.Cancel; Close(); return; }
        int failed = _errors.Count(error => error != null);
        _status.Text = failed == 0
            ? "Previews ready. Review each variant, then apply the batch."
            : $"{failed} preview(s) failed. Select the affected variants for details.";
        _apply.Enabled = _editMappings.Enabled = true;
    }

    private static Bitmap[] RenderPair(byte[] model, TextureReplacement texture)
    {
        var images = new List<Bitmap>();
        try
        {
            LodPreviewScene before = LodPreviewScene.Load(model, ClothingPreviewLod.High, texture.Original, strict: true);
            LodPreviewScene after = LodPreviewScene.Load(model, ClothingPreviewLod.High, texture.Replacement, strict: true);
            foreach (float yaw in new[] { -0.25f, MathF.PI - 0.25f })
            {
                images.Add(before.Render(512, 512, yaw, 0.12f, 1f));
                images.Add(after.Render(512, 512, yaw, 0.12f, 1f));
            }
            return images.ToArray();
        }
        catch
        {
            foreach (Bitmap image in images) image.Dispose();
            throw;
        }
    }

    private void ConfirmApply()
    {
        int failed = _errors.Count(error => error != null);
        string warning = failed == 0 ? "" : $"\n\n{failed} comparison(s) could not render. Apply these textures without a visual preview?";
        if (MessageBox.Show(this,
                $"Replace {_plan.Textures.Count} existing YTD(s) for the selected clothing item?\n\n" +
                "Each original filename, internal texture name, model, clothing number and access rule will be preserved. " +
                "Original YTDs will be backed up." + warning,
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK)
            DialogResult = DialogResult.OK;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (PictureBox picture in _pictures) picture.Image = null;
            foreach (Bitmap[]? images in _images)
                if (images != null) foreach (Bitmap image in images) image.Dispose();
        }
        base.Dispose(disposing);
    }
}
