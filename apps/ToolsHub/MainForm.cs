using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BLRP.ToolsHub;

internal sealed class MainForm : Form
{
    private static readonly Color Background = Color.FromArgb(12, 12, 28);
    private static readonly Color Card = Color.FromArgb(25, 25, 52);
    private static readonly Color Accent = Color.FromArgb(100, 149, 237);
    private static readonly Color AccentLight = Color.FromArgb(135, 206, 235);
    private static readonly Color Muted = Color.FromArgb(175, 183, 205);
    private readonly Label _updateStatus = Label("Checking for updates…", 9, Muted);
    private readonly Button _updateButton;
    private ReleaseInfo? _release;

    public MainForm()
    {
        Text = $"BLRP Tools v{Application.ProductVersion.Split('+')[0]}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(760, 580);
        ClientSize = new Size(980, 760);
        DoubleBuffered = true;
        BackColor = Background;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9F);
        _updateButton = Button("Check for updates", async (_, _) => await UpdateClicked());
        BuildUi();
        Shown += async (_, _) => await CheckForUpdates(false);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var brush = new LinearGradientBrush(ClientRectangle, Background, Color.FromArgb(22, 22, 46), 135F);
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }

    private void BuildUi()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 20, 28, 20), BackColor = Color.Transparent, ColumnCount = 1, RowCount = 3 };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(6, 0, 6, 0), Padding = new Padding(0, 0, 0, 20), RowCount = 2, ColumnCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var logo = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
            Image = Image.FromFile(Path.Combine(AppContext.BaseDirectory, "BLRP_Logo.png")), Margin = new Padding(0, 4, 14, 4) };
        header.Controls.Add(logo, 0, 0);
        header.SetRowSpan(logo, 2);
        header.Controls.Add(Label("BLRP TOOLS", 23, Color.White, FontStyle.Bold), 1, 0);
        header.Controls.Add(Label("Your BadlandsRP workspace. Choose a tool to get started.", 10, Muted), 1, 1);
        page.Controls.Add(header, 0, 0);

        // Keep card heights independent of the window height so text and buttons never collapse.
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.Transparent, Margin = Padding.Empty };
        var tools = new TableLayoutPanel { Dock = DockStyle.Top, BackColor = Color.Transparent, Margin = Padding.Empty, GrowStyle = TableLayoutPanelGrowStyle.FixedSize };
        Control[] cards =
        [
            ToolCard("Asset Studio", "Weapon skins, cups, model previews and inventory images.", @"tools\AssetStudio\BLRP.AssetStudio.dll"),
            ToolCard("Clothing Locator", "Find, preview and manage BadlandsRP clothing assets.", @"tools\ClothingLocator\BLRP.ClothingUtility.dll"),
            ToolCard("Livery Tool", "Build and install vehicle liveries and metadata.", @"tools\LiveryTool\Badlands.LiveryTool.dll"),
            ToolCard("Mapping Deconflicter", "Scan YMAP resources and identify mapping conflicts.", @"tools\MappingDeconflicter\YmapDeconflicter.dll"),
            ToolCard("Property Mapper", "Review property XML in GTA 3D, then export deployable YMAP files.", @"tools\PropertyMapper\BLRP.PropertyMapper.dll"),
            ToolCard("grzy Cloth Tool", "Build, inspect and preview GTA clothing packs.", @"tools\grzyClothTool-outfit\grzyClothTool.exe"),
            ToolCard("BadWalker", "View and edit GTA maps, archives, models and metadata.", @"tools\BadWalker\CodeWalker.exe"),
            ToolCard("NavMesh", "Generate pedestrian navigation for custom maps and inspect bake results.", @"tools\NavMesh\BLRP.NavMesh.dll"),
            ToolCard("Audio Occlusion", "Map MLO sound paths, inspect collision and tune rooms and portals.", @"tools\AudioOcclusion\BLRP.AudioOcclusion.dll"),
            ToolCard("Loading Screen Tool", "Number and convert backgrounds, then export them to the active server folder.", @"tools\LoadingScreenTool\BLRP.LoadingScreenTool.dll")
        ];
        int columns = 0;
        void ArrangeTools()
        {
            int availableWidth = viewport.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            int nextColumns = Math.Clamp(availableWidth / LogicalToDeviceUnits(290), 1, 3);
            int rows = (cards.Length + nextColumns - 1) / nextColumns;
            tools.SuspendLayout();
            if (columns != nextColumns)
            {
                // Reset scrolling when switching layouts so the first row stays reachable.
                viewport.AutoScrollPosition = Point.Empty;
                tools.Controls.Clear();
                tools.ColumnStyles.Clear();
                tools.RowStyles.Clear();
                tools.ColumnCount = nextColumns;
                tools.RowCount = rows;
                for (int column = 0; column < nextColumns; column++)
                    tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / nextColumns));
                for (int row = 0; row < rows; row++) tools.RowStyles.Add(new RowStyle(SizeType.Absolute));
                for (int index = 0; index < cards.Length; index++) tools.Controls.Add(cards[index], index % nextColumns, index / nextColumns);
                columns = nextColumns;
            }
            int rowHeight = LogicalToDeviceUnits(174);
            foreach (RowStyle row in tools.RowStyles) row.Height = rowHeight;
            tools.Height = rows * rowHeight;
            tools.ResumeLayout(true);
        }
        viewport.Controls.Add(tools);
        viewport.SizeChanged += (_, _) => ArrangeTools();
        DpiChanged += (_, _) => ArrangeTools();
        page.Controls.Add(viewport, 0, 1);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(6, 0, 6, 0), Padding = new Padding(0, 16, 0, 4), ColumnCount = 2, RowCount = 1 };
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        footer.Controls.Add(_updateStatus, 0, 0);
        _updateButton.Dock = DockStyle.Fill;
        _updateButton.Margin = Padding.Empty;
        footer.Controls.Add(_updateButton, 1, 0);
        page.Controls.Add(footer, 0, 2);
        Controls.Add(page);
        ArrangeTools();
    }

    private Control ToolCard(string title, string description, string executable)
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Card, Margin = new Padding(6, 0, 6, 12), Padding = new Padding(18) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.Controls.Add(Label(title, 12, Color.White, FontStyle.Bold), 0, 0);
        var copy = Label(description, 9.5F, Muted);
        copy.AutoEllipsis = false;
        copy.TextAlign = ContentAlignment.TopLeft;
        copy.Margin = new Padding(0, 4, 0, 6);
        layout.Controls.Add(copy, 0, 1);
        var open = Button("Open tool  →", (_, _) => Launch(executable));
        open.Dock = DockStyle.Right;
        open.Width = 112;
        open.Margin = Padding.Empty;
        open.AccessibleName = $"Open {title}";
        open.BackColor = Color.FromArgb(35, 44, 72);
        open.ForeColor = AccentLight;
        open.FlatAppearance.BorderColor = Color.FromArgb(68, 87, 124);
        layout.Controls.Add(open, 0, 2);
        panel.Controls.Add(layout);
        return panel;
    }

    private void Launch(string relativePath)
    {
        string path = Path.Combine(AppContext.BaseDirectory, relativePath);
        if (!File.Exists(path))
        {
            MessageBox.Show(this, "This tool is missing from the installation. Reinstall BLRP Tools.\n\n" + path,
                "BLRP Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        bool managedTool = IsManagedTool(path);
        var start = new ProcessStartInfo(managedTool ? Environment.ProcessPath ?? Application.ExecutablePath : path)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(path)!
        };
        if (managedTool)
        {
            start.ArgumentList.Add("--run-tool");
            start.ArgumentList.Add(path);
        }
        Process.Start(start);
    }

    private static bool IsManagedTool(string path) =>
        Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase);

    private async Task UpdateClicked()
    {
        if (_release is null) { await CheckForUpdates(true); return; }
        if (!ConfirmUpdate(_release)) return;
        try
        {
            _updateButton.Enabled = false;
            _updateStatus.Text = $"Downloading {_release.TagName}…";
            _updateButton.Text = "Downloading…";
            string zip = Path.Combine(Path.GetTempPath(), "BLRP-Tools-" + Guid.NewGuid().ToString("N") + ".zip");
            using HttpClient client = Client();
            await File.WriteAllBytesAsync(zip, await client.GetByteArrayAsync(_release.DownloadUrl));
            string updaterDirectory = Path.Combine(Path.GetTempPath(), "BLRP-Tools-Updater-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(updaterDirectory);
            string updater = Path.Combine(updaterDirectory, "BLRP.Tools.Updater.exe");
            string launcherPath = Environment.ProcessPath ?? Application.ExecutablePath;
            File.Copy(launcherPath, updater);
            var start = new ProcessStartInfo(updater) { UseShellExecute = true };
            start.ArgumentList.Add("--apply-update");
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            start.ArgumentList.Add(zip);
            start.ArgumentList.Add(AppContext.BaseDirectory);
            start.ArgumentList.Add(launcherPath);
            Process.Start(start);
            Application.Exit();
        }
        catch (Exception exception)
        {
            _updateButton.Enabled = true;
            _updateStatus.Text = "Update failed. Try again.";
            _updateButton.Text = "Install update";
            MessageBox.Show(this, exception.Message, "BLRP Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool ConfirmUpdate(ReleaseInfo release)
    {
        using var dialog = new Form
        {
            Text = "Install update",
            Icon = Icon,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            MinimumSize = new Size(560, 360),
            ClientSize = new Size(760, 520),
            Font = Font
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.Controls.Add(new Label
        {
            Text = $"You are on v{Application.ProductVersion.Split('+')[0]}. Here is what you are missing in {release.TagName}:",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        layout.Controls.Add(new TextBox
        {
            Text = release.Notes,
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true
        }, 0, 1);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
        footer.Controls.Add(new Label
        {
            Text = "The Hub will restart automatically.",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var install = new Button { Text = "INSTALL", DialogResult = DialogResult.OK, Width = 110, Height = 34 };
        var cancel = new Button { Text = "CANCEL", DialogResult = DialogResult.Cancel, Width = 110, Height = 34 };
        buttons.Controls.Add(install);
        buttons.Controls.Add(cancel);
        footer.Controls.Add(buttons, 1, 0);
        layout.Controls.Add(footer, 0, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = install;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK;
    }

    private async Task CheckForUpdates(bool showCurrent)
    {
        _updateButton.Enabled = false;
        _updateStatus.Text = "Checking for updates…";
        try
        {
            using HttpClient client = Client();
            string json = await client.GetStringAsync("https://api.github.com/repos/Badlands-RP/BLRP-Tools/releases?per_page=50");
            GithubRelease[] releases = JsonSerializer.Deserialize<GithubRelease[]>(json) ?? [];
            Version current = Version.Parse(Application.ProductVersion.Split('+')[0]);
            ReleaseInfo? update = FindUpdate(releases, current);
            if (update is not null)
            {
                _release = update;
                _updateStatus.Text = $"Update available · {update.TagName}";
                _updateButton.Text = "Install update";
            }
            else
            {
                _updateStatus.Text = $"Up to date · v{current}";
                if (showCurrent) MessageBox.Show(this, "BLRP Tools is up to date.", "BLRP Tools", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch
        {
            _updateStatus.Text = "Couldn’t check for updates. Try again.";
        }
        finally { _updateButton.Enabled = true; }
    }

    private static ReleaseInfo? FindUpdate(IEnumerable<GithubRelease> releases, Version current)
    {
        var pending = releases
            .Where(release => !release.Prerelease && Version.TryParse(release.TagName.TrimStart('v'), out Version? version) && version > current)
            .Select(release => (Release: release, Version: Version.Parse(release.TagName.TrimStart('v'))))
            .OrderBy(item => item.Version)
            .ToArray();
        if (pending.Length == 0) return null;
        GithubRelease latest = pending[^1].Release;
        GithubAsset? asset = latest.Assets.FirstOrDefault(item => item.Name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase));
        if (asset is null) return null;
        string notes = string.Join("\n\n", pending.Select(item =>
            $"{item.Release.TagName}\n{(string.IsNullOrWhiteSpace(item.Release.Body) ? "No release notes supplied." : item.Release.Body.Trim())}"));
        return new ReleaseInfo(latest.TagName, asset.DownloadUrl, notes);
    }

    private static HttpClient Client()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BLRP-Tools", Application.ProductVersion.Split('+')[0]));
        return client;
    }

    private static Label Label(string text, float size, Color color, FontStyle style = FontStyle.Regular) => new()
    {
        Text = text, Dock = DockStyle.Fill, ForeColor = color, BackColor = Color.Transparent,
        Font = new Font("Segoe UI", size, style), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
        Margin = Padding.Empty
    };

    private static Button Button(string text, EventHandler click)
    {
        var button = new Button { Text = text, BackColor = Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold), Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderColor = AccentLight;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(56, 76, 115);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(45, 63, 98);
        button.Click += click;
        return button;
    }

    internal static bool SelfTest()
    {
        GithubAsset asset = new("BLRP-Tools-v1.0.4-win-x64.zip", "https://example.invalid/update.zip");
        ReleaseInfo? update = FindUpdate(
        [
            new GithubRelease("v1.0.4", "Fourth release", false, [asset]),
            new GithubRelease("v1.0.2", "Second release", false, []),
            new GithubRelease("v1.0.1", "Installed", false, [])
        ], new Version(1, 0, 1));
        return update is { TagName: "v1.0.4" } &&
            update.Notes.IndexOf("v1.0.2", StringComparison.Ordinal) < update.Notes.IndexOf("v1.0.4", StringComparison.Ordinal) &&
            IsManagedTool("tool.dll") &&
            !IsManagedTool("grzyClothTool.exe") &&
            !IsManagedTool("CodeWalker.exe");
    }

    private sealed record ReleaseInfo(string TagName, string DownloadUrl, string Notes);
    private sealed record GithubRelease([property: JsonPropertyName("tag_name")] string TagName,
        [property: JsonPropertyName("body")] string? Body,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("assets")] GithubAsset[] Assets);
    private sealed record GithubAsset([property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string DownloadUrl);
}
