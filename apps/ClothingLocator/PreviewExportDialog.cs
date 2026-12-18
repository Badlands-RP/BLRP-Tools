using System.Text.Json;

namespace BLRP.ClothingLocator;

internal sealed record PreviewExportSettings(string Root, string Output, string Blacklists, int GameBuild, int Size, string BucketName);

internal sealed class LatestPreviewProgress<T> : IProgress<T> where T : class
{
    private T? _latest;
    public void Report(T value) => Interlocked.Exchange(ref _latest, value);
    public T? Take() => Interlocked.Exchange(ref _latest, null);
}

internal sealed class PreviewExportDialog : Form
{
    private readonly TextBox _output = new() { Dock = DockStyle.Fill };
    private readonly TextBox _blacklists = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown _build = new() { Minimum = 1604, Maximum = 9999, Value = 3095, Width = 90 };
    private readonly ComboBox _size = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 85 };
    private readonly CheckBox _restricted = new() { Text = "Include group-restricted items (local review only)", AutoSize = true };
    private readonly TextBox _bucket = new() { Dock = DockStyle.Fill, Text = "blrp-cdn" };
    private readonly TextBox _keyId = new() { Dock = DockStyle.Fill, Text = Environment.GetEnvironmentVariable("BLRP_B2_KEY_ID") ?? "" };
    private readonly TextBox _applicationKey = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true,
        Text = Environment.GetEnvironmentVariable("BLRP_B2_APPLICATION_KEY") ?? "" };
    private readonly TextBox _publicUrl = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly Button _render = new() { Text = "Render thumbnails locally", AutoSize = true };
    private readonly Button _publish = new() { Text = "Publish public thumbnails...", AutoSize = true };
    private readonly Button _cancel = new() { Text = "Close", AutoSize = true };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Top, Height = 18 };
    private readonly Label _status = new() { Text = "Ready. Rendering does not publish anything.", AutoSize = true, MaximumSize = new Size(670, 0) };
    private readonly ToolTip _help = new();
    private readonly string _root;
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BLRP", "ClothingUtility", "store-thumbnails.json");
    private CancellationTokenSource? _cancellation;
    private readonly Button _browseOutput;
    private readonly Button _browseBlacklists;

    public PreviewExportDialog(string root)
    {
        _root = Path.GetFullPath(root);
        Text = "Clothing store thumbnails";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        ClientSize = new Size(760, 760);
        MinimumSize = new Size(620, 550);
        Font = new Font("Segoe UI", 9);
        _output.Text = Path.Combine(Path.GetDirectoryName(_root)!, "BLRP-Clothing-Preview-Staging");
        _blacklists.Text = Path.Combine(_root, "blrp_clothingstore", "blacklists");
        _size.Items.AddRange(new object[] { 128, 256, 384, 512 });
        _size.SelectedItem = 256;
        LoadSettings();
        _browseOutput = BrowseButton(_output, "Choose the local thumbnail staging folder");
        _browseBlacklists = BrowseButton(_blacklists, "Choose the current server blacklist folder");

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16), ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        void Row(Control control, Control? trailing = null)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(control, 0, row);
            if (trailing == null) layout.SetColumnSpan(control, 2);
            else layout.Controls.Add(trailing, 1, row);
        }
        Label Copy(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(550, 0), Margin = new Padding(3, 4, 3, 3) };
        FlowLayoutPanel Actions(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            panel.Controls.AddRange(controls);
            return panel;
        }

        Row(Copy("1. Render locally"));
        Row(Copy("Builds transparent WebP images and index files for Rockstar and custom clothing, for both genders. The app may replace or remove thumbnails from an earlier render in this folder. It does not edit clothing source files."));
        Row(Copy("Local output folder"));
        Row(_output, _browseOutput);
        Row(Copy("Current server blacklist folder (read only)"));
        Row(_blacklists, _browseBlacklists);
        Row(Actions(Copy("Server game build"), _build, Copy("Square image size (px)"), _size));
        Row(Copy("Use the server's clothing game build so IDs match its blacklists. Fully blocked items are always excluded."));
        Row(_restricted);
        Row(Actions(_render));

        Row(Copy("2. Publish public thumbnails (optional)"));
        Row(Copy("Requires a finished public-only render with no errors. Anyone with an uploaded image URL can view it. This does not remove older uploads, upload the local indexes, or edit server config."));
        Row(Copy("Backblaze bucket"));
        Row(_bucket);
        Row(Copy("Application key ID"));
        Row(_keyId);
        Row(Copy("Application key (not saved)"));
        Row(_applicationKey);
        Row(Actions(_publish));
        Row(Copy("CDN URL verified by this publish"));
        Row(_publicUrl);
        Row(_progress);
        Row(_status);
        Row(Actions(_cancel));
        _help.SetToolTip(_build, "Use the game build configured for the target FiveM server.");
        _help.SetToolTip(_blacklists, "Choose the folder containing the current male and female freemode blacklist Lua files.");
        _help.SetToolTip(_keyId, "Can be provided via BLRP_B2_KEY_ID. The key must allow listing and writing in clothing-previews/.");
        _help.SetToolTip(_applicationKey, "Can be provided via BLRP_B2_APPLICATION_KEY. It is not stored by this dialog.");
        _help.SetToolTip(_publicUrl, "Select and copy this URL for clothing_preview_url in your server config.");
        scroll.Controls.Add(layout);
        Controls.Add(scroll);

        _render.Click += async (_, _) => await RenderAsync();
        _publish.Click += async (_, _) => await PublishAsync();
        _cancel.Click += (_, _) => { if (_cancellation != null) CancelWork(); else Close(); };
        FormClosing += (_, e) =>
        {
            if (_cancellation == null) return;
            e.Cancel = true;
            CancelWork();
        };
        FormClosed += (_, _) => _help.Dispose();
    }

    private void CancelWork()
    {
        _cancellation?.Cancel();
        _cancel.Enabled = false;
        _cancel.Text = "Stopping...";
        _status.Text = "Waiting for current operations to stop. Completed work is not rolled back.";
    }

    private void LoadSettings()
    {
        if (!File.Exists(SettingsPath)) return;
        try
        {
            PreviewExportSettings? settings = JsonSerializer.Deserialize<PreviewExportSettings>(File.ReadAllText(SettingsPath));
            if (settings == null || !string.Equals(settings.Root, _root, StringComparison.OrdinalIgnoreCase)) return;
            _output.Text = settings.Output;
            _blacklists.Text = settings.Blacklists;
            if (settings.GameBuild >= _build.Minimum && settings.GameBuild <= _build.Maximum) _build.Value = settings.GameBuild;
            if (_size.Items.Contains(settings.Size)) _size.SelectedItem = settings.Size;
            if (!string.IsNullOrWhiteSpace(settings.BucketName)) _bucket.Text = settings.BucketName;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _status.Text = "Could not load saved settings. Check the folders and target build.";
        }
    }

    private void SaveSettings()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new PreviewExportSettings(
            _root, _output.Text.Trim(), _blacklists.Text.Trim(), (int)_build.Value, (int)_size.SelectedItem!, _bucket.Text.Trim())));
    }

    private Button BrowseButton(TextBox target, string title)
    {
        var button = new Button { Text = "Browse...", Dock = DockStyle.Fill, AutoSize = true };
        _help.SetToolTip(button, title);
        button.Click += (_, _) =>
        {
            using var picker = new FolderBrowserDialog { SelectedPath = target.Text, UseDescriptionForTitle = true, Description = title };
            if (picker.ShowDialog(this) == DialogResult.OK) target.Text = picker.SelectedPath;
        };
        return button;
    }

    private async Task RenderAsync()
    {
        string output = _output.Text.Trim(), blacklists = _blacklists.Text.Trim();
        int build = (int)_build.Value, size = (int)_size.SelectedItem!;
        bool publicOnly = !_restricted.Checked;
        var progress = new LatestPreviewProgress<ClothingPreviewProgress>();
        await RunAsync("Reading GTA archives and clothing records...",
            "Rendering stopped. Completed thumbnails are cached; render again to resume.",
            token => Task.Run(() => ClothingPreviewExporter.RunAsync(_root, blacklists, output, build, size, publicOnly, progress, token), token),
            () =>
            {
                if (progress.Take() is not { } value) return;
                SetProgress(value.Completed, value.Total, $"{value.Completed:N0}/{value.Total:N0} checked. {value.Written:N0} rendered, {value.Unchanged:N0} reused, {value.Restricted:N0} excluded, {value.Failed:N0} errors.");
            },
            result =>
            {
                string ending = result.Failed > 0 ? "Fix render errors before publishing." :
                    publicOnly ? "You can review and publish these public thumbnails separately." : "Local review only. Render public-only thumbnails to publish.";
                _status.Text = $"Local render finished: {result.Written:N0} new, {result.Unchanged:N0} reused, {result.Restricted:N0} excluded, {result.Failed:N0} errors.\n{ending}\nDetails: {result.ManifestPath}";
            });
    }

    private async Task PublishAsync()
    {
        string output = _output.Text.Trim(), blacklists = _blacklists.Text.Trim();
        string bucket = _bucket.Text.Trim(), keyId = _keyId.Text.Trim(), applicationKey = _applicationKey.Text.Trim();
        ClothingPreviewManifest manifest;
        try
        {
            if (bucket == "" || keyId == "" || applicationKey == "")
                throw new InvalidOperationException("Enter the bucket, application key ID and application key before publishing.");
            manifest = BackblazePreviewUpload.ReadPublicExport(output);
            if (manifest.GameBuild != (int)_build.Value || manifest.Size != (int)_size.SelectedItem!)
                throw new InvalidOperationException("The staged thumbnails use a different game build or image size. Render again before publishing.");
            BackblazePreviewUpload.CheckCurrentRestrictions(manifest, blacklists);
            int images = manifest.Images.Values.Select(image => image.ImageHash).Distinct(StringComparer.Ordinal).Count();
            string summary = $"Publish up to {images:N0} unique public WebP images from:\n{Path.GetFullPath(output)}\n\nDestination: {bucket}/clothing-previews/\nAnyone with an uploaded image URL can view it. Older uploads will stay online.";
            if (MessageBox.Show(this, summary, "Confirm public thumbnail upload", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
            return;
        }

        _publicUrl.Clear();
        var progress = new LatestPreviewProgress<PreviewUploadProgress>();
        await RunAsync("Checking the staged files and existing Backblaze previews...",
            "Publishing stopped. Any files already uploaded remain online. Publish again to resume.",
            token => Task.Run(() => BackblazePreviewUpload.RunAsync(output, bucket, keyId, applicationKey, progress, token, blacklists, manifest), token),
            () =>
            {
                if (progress.Take() is not { } value) return;
                SetProgress(value.Completed, value.Total, $"{value.Completed:N0}/{value.Total:N0} checked. {value.Uploaded:N0} uploaded, {value.Unchanged:N0} already online.");
            },
            result =>
            {
                _publicUrl.Text = result.PublicUrl;
                _status.Text = $"Published {result.Uploaded:N0}; {result.Unchanged:N0} already online. Use the CDN URL in your server config (clothing_preview_url). Local indexes still need deploying.";
            });
    }

    private async Task RunAsync<T>(string start, string cancelled, Func<CancellationToken, Task<T>> action,
        Action report, Action<T> complete)
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        Control[] inputs = [_output, _blacklists, _browseOutput, _browseBlacklists, _build, _size, _restricted,
            _bucket, _keyId, _applicationKey, _render, _publish];
        foreach (Control input in inputs) input.Enabled = false;
        _cancel.Text = "Cancel";
        _progress.Value = 0;
        _progress.Style = ProgressBarStyle.Marquee;
        _status.Text = start;
        using var refresh = new System.Windows.Forms.Timer { Interval = 250 };
        refresh.Tick += (_, _) => { if (!cancellation.IsCancellationRequested) report(); };
        refresh.Start();
        try
        {
            SaveSettings();
            T result = await action(cancellation.Token);
            _progress.Value = _progress.Maximum;
            complete(result);
        }
        catch (OperationCanceledException) { _status.Text = cancelled; }
        catch (Exception exception) { _status.Text = exception.Message; }
        finally
        {
            refresh.Stop();
            _cancellation = null;
            foreach (Control input in inputs) input.Enabled = true;
            _cancel.Text = "Close";
            _cancel.Enabled = true;
            _progress.Style = ProgressBarStyle.Continuous;
        }
    }

    private void SetProgress(int complete, int total, string status)
    {
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Maximum = Math.Max(1, total);
        _progress.Value = Math.Min(complete, _progress.Maximum);
        _status.Text = status;
    }
}
