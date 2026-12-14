using System.Drawing.Imaging;

namespace Badlands.LiveryTool;

internal sealed class LiveryTemplateForm : Form
{
    private readonly CatalogVehicle vehicle;
    private readonly string gtaFolder, dlc;
    private readonly CancellationTokenSource cancellation = new();
    private readonly ComboBox surface = new() { Width = 380, DropDownWidth = 800, MaxDropDownItems = 12, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Template surface" };
    private readonly ComboBox channel = new() { Width = 100, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Template UV channel" };
    private readonly ComboBox resolution = new() { Width = 155, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Template resolution" };
    private readonly PictureBox canvas = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(12), AutoEllipsis = true };
    private readonly ProgressBar loading = new() { Dock = DockStyle.Bottom, Height = 5, Style = ProgressBarStyle.Marquee };
    private readonly Button save = new LiveryButton { Text = "Save PNG…", Primary = true, Enabled = false, AccessibleName = "Save livery template" };
    private readonly CheckBox reference = new() { AutoSize = true, Text = "Include reference artwork", Enabled = false };
    private WireframeSurface[] surfaces = [];
    private UvEdge[] edges = [];
    private Color line = Color.Black;
    private Bitmap? referenceImage;
    private bool updating;
    private int generation;

    public LiveryTemplateForm(CatalogVehicle vehicle, string gtaFolder, string dlc)
    {
        this.vehicle = vehicle; this.gtaFolder = gtaFolder; this.dlc = dlc;
        Text = vehicle.Model + " — Livery template";
        Size = new Size(950, 850); MinimumSize = new Size(740, 670); StartPosition = FormStartPosition.CenterParent;
        var heading = new Label { Dock = DockStyle.Top, Height = 72, Padding = new Padding(16), Text = "Generate a livery template\r\nThe vehicle’s existing UV layout, ready to paint in your image editor." };
        var options = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 120, Padding = new Padding(12), AutoScroll = true };
        options.Controls.AddRange([new Label { Text = "Surface", AutoSize = true, Padding = new Padding(0, 7, 0, 0) }, surface, channel, resolution]);
        resolution.Items.AddRange(["1024 × 1024", "2048 × 2048", "4096 × 4096"]); resolution.SelectedIndex = 1;
        var color = new LiveryButton { Text = "Line colour…" };
        color.Click += (_, _) => { using var picker = new ColorDialog { Color = line, FullOpen = true }; if (picker.ShowDialog(this) == DialogResult.OK) { line = picker.Color; Redraw(); } };
        var browseReference = new LiveryButton { Text = "Reference image…" };
        browseReference.Click += (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "Artwork|*.png;*.jpg;*.jpeg;*.bmp", Title = "Optional artwork underneath the wireframe" };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                using var source = Image.FromFile(picker.FileName);
                var next = new Bitmap(source); referenceImage?.Dispose(); referenceImage = next;
                reference.Enabled = true; reference.Checked = true; Redraw();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not load reference image"); }
        };
        options.Controls.AddRange([color, browseReference, reference]);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, Padding = new Padding(12), FlowDirection = FlowDirection.RightToLeft };
        var close = new LiveryButton { Text = "Close" }; close.Click += (_, _) => Close();
        footer.Controls.AddRange([save, close]);
        var backing = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16) };
        backing.Controls.Add(canvas);
        Controls.Add(backing); Controls.Add(options); Controls.Add(heading); Controls.Add(status); Controls.Add(loading); Controls.Add(footer);
        surface.SelectedIndexChanged += (_, _) => { if (!updating) SelectSurface(); };
        channel.SelectedIndexChanged += async (_, _) => { if (!updating) await RefreshEdges(); };
        reference.CheckedChanged += (_, _) => Redraw();
        save.Click += (_, _) => Save();
        Shown += async (_, _) => await LoadModel();
        FormClosed += (_, _) => { generation++; cancellation.Cancel(); canvas.Image?.Dispose(); canvas.BackgroundImage?.Dispose(); referenceImage?.Dispose(); };
        LiveryTheme.Apply(this);
        canvas.BackColor = Color.FromArgb(225, 228, 233);
        var checker = new Bitmap(24, 24);
        using (var graphics = Graphics.FromImage(checker))
        { graphics.Clear(Color.FromArgb(225, 228, 233)); using var brush = new SolidBrush(Color.FromArgb(195, 201, 211)); graphics.FillRectangle(brush, 0, 0, 12, 12); graphics.FillRectangle(brush, 12, 12, 12, 12); }
        canvas.BackgroundImage = checker; canvas.BackgroundImageLayout = ImageLayout.Tile;
        status.Text = "Loading the vehicle mesh…";
    }

    private async Task LoadModel()
    {
        try
        {
            var model = await VehiclePreviewAssets.ReadModel(vehicle, gtaFolder, dlc, cancellation.Token,
                new Progress<string>(message => { if (!IsDisposed) status.Text = message; }));
            surfaces = await Task.Run(() => LiveryWireframe.Surfaces(model), cancellation.Token);
            if (IsDisposed) return;
            if (surfaces.Length == 0) throw new InvalidDataException("This model has no readable texture coordinates. Ask its creator for a livery template.");
            updating = true;
            if (surfaces.Any(item => item.Livery)) surface.Items.Add("All livery surfaces (recommended)");
            surface.Items.AddRange(surfaces.Cast<object>().ToArray());
            surface.SelectedIndex = 0;
            updating = false; SelectSurface();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed) { status.Text = ex.Message; loading.Visible = false; } }
    }

    private WireframeSurface[] SelectedSurfaces => surface.SelectedItem is WireframeSurface selected ? [selected] : surfaces.Where(item => item.Livery).ToArray();
    private async void SelectSurface()
    {
        updating = true; channel.Items.Clear();
        int[] channels = SelectedSurfaces.SelectMany(item => item.Channels).Distinct().Order().ToArray();
        foreach (int value in channels) channel.Items.Add(new UvChoice(value));
        int preferred = SelectedSurfaces.All(item => item.Livery) ? 1 : 0;
        channel.SelectedIndex = Math.Max(0, Array.IndexOf(channels, preferred));
        updating = false; await RefreshEdges();
    }

    private async Task RefreshEdges()
    {
        int current = ++generation; save.Enabled = false; loading.Visible = true;
        canvas.Image?.Dispose(); canvas.Image = null;
        if (channel.SelectedItem is not UvChoice choice) { loading.Visible = false; return; }
        var selected = SelectedSurfaces;
        status.Text = "Drawing the UV layout…";
        try
        {
            var next = await Task.Run(() => LiveryWireframe.Edges(selected, choice.Channel, cancellation.Token), cancellation.Token);
            if (IsDisposed || current != generation) return;
            edges = next; Redraw(); save.Enabled = true;
            status.Text = selected.All(item => item.Livery) && choice.Channel == 1
                ? "Ready. Saves a transparent PNG at the selected resolution. Paint underneath the wireframe in your image editor."
                : "Manual UV selection: confirm this layout matches the vehicle’s livery texture. Exporting a UV layout does not add livery support.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed && current == generation) status.Text = ex.Message; }
        finally { if (!IsDisposed && current == generation) loading.Visible = false; }
    }

    private void Redraw()
    {
        if (edges.Length == 0 || IsDisposed) return;
        var image = LiveryWireframe.Render(edges, 768, line, reference.Checked ? referenceImage : null);
        var old = canvas.Image; canvas.Image = image; old?.Dispose();
    }

    private void Save()
    {
        int size = resolution.SelectedIndex switch { 0 => 1024, 2 => 4096, _ => LiveryWireframe.DefaultSize };
        using var picker = new SaveFileDialog { Filter = "PNG template|*.png", DefaultExt = "png", AddExtension = true, FileName = $"{vehicle.Model}_livery_template_{size}.png", Title = "Save livery template" };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using var image = LiveryWireframe.Render(edges, size, line, reference.Checked ? referenceImage : null);
            image.Save(picker.FileName, ImageFormat.Png);
            status.Text = $"Saved {size} × {size}: {picker.FileName}";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not save template"); }
    }

    private sealed record UvChoice(int Channel) { public override string ToString() => "UV " + (Channel + 1); }
}
