using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

namespace BLRP.ClothingLocator;

internal sealed class MainForm : Form
{
    private const string NoBlacklistBusiness = "Everyone (public)";
    private static readonly string[] CommonBlacklistGroups =
    [
        "LEO", "LSFD", "LEO|LSFD", "LSPD", "Sheriff", "SAHP", "FIB", "NYSP",
        "Dispatch", "Ranger", "LEO|Ranger", "DOC", "DOJ"
    ];
    private static readonly Color BackgroundTop = Color.FromArgb(12, 12, 28);
    private static readonly Color BackgroundBottom = Color.FromArgb(20, 20, 40);
    private static readonly Color CardTop = Color.FromArgb(20, 20, 40);
    private static readonly Color CardBottom = Color.FromArgb(30, 30, 60);
    private static readonly Color InputBackground = Color.FromArgb(40, 40, 80);
    private static readonly Color Accent = Color.FromArgb(100, 149, 237);
    private static readonly Color AccentLight = Color.FromArgb(135, 206, 235);
    private static readonly Color TextPrimary = Color.White;
    private static readonly Color TextMuted = Color.FromArgb(180, 200, 215, 240);

    private readonly TextBox _rootPath = CreateTextBox();
    private readonly ComboBox _gender = CreateComboBox();
    private readonly ComboBox _component = CreateComboBox();
    private readonly TextBox _customStart = CreateTextBox();
    private readonly Label _firstCustomHint = CreateLabel("", 10, AccentLight);
    private readonly NumericUpDown _clothingNumber = CreateNumberInput(0, 10000);
    private readonly TextBox _manualFile = CreateTextBox();
    private readonly ComboBox _business = CreateComboBox();
    private readonly TextBox _businessSearch = CreateTextBox();
    private IReadOnlyList<string> _businessOptions = [];
    private readonly DataGridView _results = new();
    private readonly CheckBox _optimizeImportedTextures = new()
    {
        Text = "Optimise incoming textures to 2K",
        Checked = true,
        Dock = DockStyle.Fill,
        ForeColor = Color.LightSkyBlue
    };
    private readonly ComboBox _qualityGender = CreateComboBox();
    private readonly ComboBox _qualityComponent = CreateComboBox();
    private readonly ComboBox _qualityPack = CreateComboBox();
    private readonly RowStyle _qualityFilterRow = new(SizeType.Absolute, 0);
    private readonly List<Button> _taskButtons = new();
    private readonly List<Panel> _taskViewports = new();
    private readonly TableLayoutPanel _qualityFilters = new()
    {
        Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty,
        ColumnCount = 7, RowCount = 1, Visible = false
    };
    private bool _showingQualityResults;
    private bool _updatingQualityFilters;
    private readonly Label _status = CreateLabel("READY", 9, AccentLight, FontStyle.Bold);
    private readonly Label _resultCount = CreateLabel("0 RESULTS", 9, TextMuted, FontStyle.Bold);
    private readonly BlrpProgress _progress = new();
    private readonly Dictionary<(Gender Gender, string Component), int> _offsets = new();
    private readonly Button _extractBaseFiles;
    private readonly Button _replaceDrawable;
    private readonly Button _replaceTexture;
    private readonly Button _deleteDrawable;
    private readonly Button _blacklistDrawable;
    private readonly Button _editYmtSettings;
    private readonly Button _copyResultPath;
    private readonly Button _openResultPath;
    private readonly Button _openPreview;
    private readonly Button _previewItem;
    private readonly List<Control> _repoActions = new();
    private readonly Button _duplicateIntoCategory;
    private readonly Button _previewOutfit;
    private readonly Button _removeOutfitItem;
    private readonly Button _clearOutfit;
    private readonly Button _refreshBusinesses;
    private readonly Button _combineBlacklist;
    private readonly Button _blacklistExport;
    private readonly Button _scanQuality;
    private readonly Button _exportQuality;
    private readonly Button _generateLods;
    private readonly Button _optimizeExternal;
    private readonly ListBox _outfitItems = new();
    private readonly List<ClothingEntry> _outfit = new();

    private ClothingCatalog? _catalog;
    private BaseGameCatalog? _baseGameCatalog;
    private BaseGameClothingEntry? _selectedBaseEntry;
    private IReadOnlyDictionary<string, GitFileChange> _gitHistory = new Dictionary<string, GitFileChange>(StringComparer.OrdinalIgnoreCase);

    public MainForm(bool initialiseWorkspace = true)
    {
        Text = $"BLRP Clothing Utility v{typeof(MainForm).Assembly.GetName().Version?.ToString(3)}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1030, 740);
        ClientSize = new Size(1220, 860);
        BackColor = BackgroundTop;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 11F);
        DoubleBuffered = true;

        _extractBaseFiles = CreateButton("Export selected item…", ExtractBaseFiles, true);
        _extractBaseFiles.Enabled = false;
        _replaceDrawable = CreateButton("Replace model…", async (_, _) => await ReplaceDrawableAsync(), true);
        _replaceDrawable.Enabled = false;
        _replaceTexture = CreateButton("Replace textures...", async (_, _) => await ReplaceTextureAsync(), true);
        _replaceTexture.Enabled = false;
        _deleteDrawable = CreateButton("Delete item…", async (_, _) => await DeleteDrawableAsync());
        _blacklistDrawable = CreateButton("Set item access…", async (_, _) => await BlacklistDrawableAsync(), true);
        _deleteDrawable.Enabled = _blacklistDrawable.Enabled = false;
        _editYmtSettings = CreateButton("Edit game settings…", async (_, _) => await EditYmtSettingsAsync(), true);
        _editYmtSettings.Enabled = false;
        _copyResultPath = CreateButton("Copy full path", CopyResultPath);
        _copyResultPath.Enabled = false;
        _openResultPath = CreateButton("Open folder", OpenResultPath);
        _openResultPath.Enabled = false;
        _openResultPath.AccessibleDescription = "Open File Explorer and select the model file.";
        _openPreview = CreateButton("Add to outfit", AddSelectedToOutfit, true);
        _openPreview.Enabled = false;
        _previewItem = CreateButton("Preview item", PreviewSelectedItem, true);
        _previewItem.Enabled = false;
        _duplicateIntoCategory = CreateButton("Copy to another slot…", async (_, _) => await DuplicateIntoCategoryAsync(), true);
        _duplicateIntoCategory.Enabled = false;
        _previewOutfit = CreateButton("Preview outfit", PreviewOutfit, true);
        _previewOutfit.Enabled = false;
        _removeOutfitItem = CreateButton("Remove item", RemoveOutfitItem);
        _removeOutfitItem.Enabled = false;
        _clearOutfit = CreateButton("Clear outfit", ClearOutfit);
        _clearOutfit.Enabled = false;
        _refreshBusinesses = CreateButton("Refresh groups", async (_, _) => await RefreshBusinessesAsync(true), true);
        _combineBlacklist = CreateButton("Combine groups…", (_, _) => CombineBlacklistGroups(), true);
        _blacklistExport = CreateButton("Open blacklist bundles…", async (_, _) => await OpenBlacklistExportAsync(), true);
        _scanQuality = CreateButton("Audit repo", async (_, _) => await ScanQualityAsync(), true);
        _exportQuality = CreateButton("Export visible rows…", ExportQualityCsv);
        _exportQuality.Enabled = false;
        _generateLods = CreateButton("Review model LODs…", async (_, _) => await GenerateLodsAsync());
        _optimizeExternal = CreateButton("Review external YDD…", async (_, _) => await OptimizeExternalAsync());
        _generateLods.Enabled = false;

        foreach (ComponentDefinition component in ClothingComponents.All)
        {
            _offsets[(Gender.Male, component.Code)] = component.MaleBaseOffset;
            _offsets[(Gender.Female, component.Code)] = component.FemaleBaseOffset;
        }

        BuildInterface();
        WireEvents();

        _rootPath.Text = ImportDirectories.RememberedWorkspace ??
            (Directory.Exists(@"D:\BadlandsRP_EUP") ? @"D:\BadlandsRP_EUP" : string.Empty);
        _gender.Items.AddRange(new object[] { Gender.Male, Gender.Female });
        _component.DataSource = ClothingComponents.All.ToList();
        _component.DisplayMember = nameof(ComponentDefinition.Display);
        _business.Items.Add(NoBlacklistBusiness);
        _business.SelectedIndex = 0;
        _gender.SelectedIndex = 0;
        _component.SelectedIndex = 6;

        if (initialiseWorkspace) Shown += async (_, _) =>
        {
            if (Directory.Exists(_rootPath.Text))
            {
                await ScanAsync();
            }
            else if (ImportDirectories.RememberedWorkspace != null)
            {
                SetStatus("The saved EUP folder is unavailable. Reconnect it and scan, or choose another folder.", true);
            }
            await RefreshBusinessesAsync(false);
        };
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var brush = new LinearGradientBrush(ClientRectangle, BackgroundTop, BackgroundBottom, 135F);
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }

    private void BuildInterface()
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(18, 12, 18, 12),
            ColumnCount = 1, RowCount = 5
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 102));
        var tasksRow = new RowStyle(SizeType.Absolute, 251);
        page.RowStyles.Add(tasksRow);
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        page.Controls.Add(BuildHeader(), 0, 0);
        page.Controls.Add(BuildRootCard(), 0, 1);
        page.Controls.Add(BuildTaskTabs(tasksRow), 0, 2);
        page.Controls.Add(BuildResultsCard(), 0, 3);
        page.Controls.Add(BuildStatusBar(), 0, 4);
        Controls.Add(page);
    }

    private Control BuildHeader()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Color.Transparent, ColumnCount = 2, RowCount = 2
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 53));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var logo = new PictureBox
        {
            Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 10, 6)
        };
        string logoPath = Path.Combine(AppContext.BaseDirectory, "BLRP_Logo.png");
        if (File.Exists(logoPath)) logo.Image = Image.FromFile(logoPath);
        layout.Controls.Add(logo, 0, 0);
        layout.SetRowSpan(logo, 2);
        layout.Controls.Add(CreateLabel("Clothing Utility", 20, TextPrimary, FontStyle.Bold), 1, 0);
        layout.Controls.Add(CreateLabel("BadlandsRP  /  EUP workspace", 9, TextMuted), 1, 1);
        return layout;
    }

    private Control BuildRootCard()
    {
        var card = new BlrpCard(CardTop, CardBottom, Accent)
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), Padding = new Padding(12, 6, 12, 4)
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 133));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(CreateLabel("Target EUP workspace", 9, AccentLight, FontStyle.Bold), 0, 0);
        _rootPath.AccessibleName = "Target EUP workspace folder";
        _rootPath.Dock = DockStyle.Fill;
        layout.Controls.Add(_rootPath, 0, 1);
        layout.Controls.Add(CreateButton("Choose folder…", BrowseRoot), 1, 1);
        layout.Controls.Add(CreateButton("Scan folder", async (_, _) => await ScanAsync(), true), 2, 1);
        var hint = CreateLabel("Choose the BadlandsRP EUP repository, then scan it to index models and textures. Scanning does not edit clothing files.", 10, TextMuted);
        layout.Controls.Add(hint, 0, 2);
        layout.SetColumnSpan(hint, 3);
        card.Controls.Add(layout);
        return card;
    }

    private Control BuildTaskTabs(RowStyle outerRow)
    {
        const int navigationHeight = 44;
        var tasks = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = BackgroundBottom, Margin = new Padding(0, 0, 0, 7)
        };
        tasks.RowStyles.Add(new RowStyle(SizeType.Absolute, navigationHeight));
        tasks.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var navigation = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty,
            BackColor = BackgroundBottom, AccessibleName = "Clothing utility tasks",
            AccessibleRole = AccessibleRole.PageTabList
        };
        var host = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = BackgroundBottom };
        tasks.Controls.Add(navigation, 0, 0);
        tasks.Controls.Add(host, 0, 1);

        int active = -1;
        var pageHeights = new List<int>();
        AddPage("Find && Preview", 152, BuildSearchCard(), 214);
        AddPage("Import && Edit", 145, BuildEditCard(), ImportAudienceHeight + ActionRowsHeight(5));
        AddPage("Quality", 117, BuildQualityCard(), ActionRowsHeight(2));
        AddPage("Store Tools", 133, BuildStoreCard(), ActionRowsHeight(1));
        SelectPage(0);
        tasks.HandleCreated += (_, _) => FitViewport();
        ClientSizeChanged += (_, _) => FitViewport();
        DpiChanged += (_, _) => FitViewport();
        return tasks;

        void AddPage(string title, int buttonWidth, Control content, int contentHeight)
        {
            int index = _taskButtons.Count;
            Button button = CreateButton(title, (_, _) => SelectPage(index));
            button.Dock = DockStyle.None;
            button.Size = new Size(buttonWidth, 37);
            button.Margin = new Padding(0, 3, 6, 4);
            button.AccessibleRole = AccessibleRole.PageTab;
            button.PreviewKeyDown += (_, e) =>
            {
                if (e.KeyCode is Keys.Left or Keys.Right or Keys.Home or Keys.End) e.IsInputKey = true;
            };
            button.KeyDown += (_, e) =>
            {
                int total = _taskButtons.Count;
                int next = e.KeyCode switch
                {
                    Keys.Left => (index + total - 1) % total,
                    Keys.Right => (index + 1) % total,
                    Keys.Home => 0,
                    Keys.End => total - 1,
                    _ => -1
                };
                if (next < 0) return;
                SelectPage(next);
                _taskButtons[next].Focus();
                e.Handled = e.SuppressKeyPress = true;
            };
            navigation.Controls.Add(button);
            _taskButtons.Add(button);

            var viewport = new Panel
            {
                Dock = DockStyle.Fill, AutoScroll = true, Visible = false, BackColor = BackgroundBottom,
                Padding = new Padding(6), AccessibleName = title.Replace("&&", "&"), AccessibleRole = AccessibleRole.PropertyPage
            };
            content.Dock = DockStyle.Top;
            content.Height = contentHeight;
            viewport.Controls.Add(content);
            host.Controls.Add(viewport);
            _taskViewports.Add(viewport);
            pageHeights.Add(contentHeight);
        }

        void SelectPage(int index)
        {
            if (active == index) return;
            host.SuspendLayout();
            try
            {
                if (active >= 0)
                {
                    _taskViewports[active].Hide();
                    SetTaskButton(_taskButtons[active], false);
                }
                active = index;
                _taskViewports[active].BringToFront();
                _taskViewports[active].Show();
                SetTaskButton(_taskButtons[active], true);
            }
            finally { host.ResumeLayout(); }
        }

        void FitViewport()
        {
            int tallest = 0;
            for (int i = 0; i < _taskViewports.Count; i++)
            {
                Panel viewport = _taskViewports[i];
                Control content = viewport.Controls[0];
                int needed = Math.Max(pageHeights[i], content.GetPreferredSize(new Size(host.Width, 0)).Height);
                content.Height = needed;
                int scrollHeight = needed + viewport.Padding.Vertical;
                viewport.AutoScrollMinSize = new Size(0, scrollHeight);
                tallest = Math.Max(tallest, scrollHeight);
            }
            int preferred = navigationHeight + tallest + tasks.Margin.Vertical + 10;
            int available = Math.Max(161, ClientSize.Height - 455);
            int height = Math.Min(preferred, available);
            if (outerRow.Height == height) return;
            outerRow.Height = height;
            tasks.Parent?.PerformLayout();
        }

        static void SetTaskButton(Button button, bool selected)
        {
            button.BackColor = selected ? Color.FromArgb(39, 82, 151) : InputBackground;
            button.FlatAppearance.BorderColor = selected ? AccentLight : Color.FromArgb(86, 105, 150);
            button.FlatAppearance.MouseOverBackColor = selected ? Color.FromArgb(49, 97, 177) : Color.FromArgb(55, 55, 100);
            button.AccessibleDescription = selected ? "Current task" : "Switch task";
        }
    }
    private const int ActionRowHeight = 45;
    private const int ImportAudienceHeight = 104;
    private static int ActionRowsHeight(int rows) => rows * ActionRowHeight + 6;
    private Control BuildEditCard()
    {
        var addModel = CreateButton("Add model...", async (_, _) => await ImportModelAsync(), true);
        var addTextures = CreateButton("Add texture variants...", async (_, _) => await ImportTextureAsync(), true);
        _repoActions.AddRange([addModel, addTextures]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ImportAudienceHeight));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(BuildImportAudience(), 0, 0);
        layout.Controls.Add(BuildActionPanel(
            (addModel, "Add a model and textures to a free clothing number."),
            (addTextures, "Append new texture variants to an existing item."),
            (_replaceTexture, "Replace one or many existing variants, with before/after previews."),
            (_duplicateIntoCategory, "Copy the selected item to a new slot; leave the source in place."),
            (_replaceDrawable, "Swap model and textures; keep its number and access rules."),
            (_blacklistDrawable, "Edit who can wear the selected existing item. Separate from the new-item default above."),
            (_editYmtSettings, "Edit game metadata such as rendering, audio, heels or hat hair scaling."),
            (_deleteDrawable, "Remove streamed files and free the slot. Existing access rules stay."),
            (_optimizeImportedTextures, "Resize incoming textures. Embedded ones are flagged, not changed."),
            (BuildKeepBackups(), "Save supported local originals before changes. Not a full repo backup.")), 0, 1);
        return layout;
    }

    private Control BuildImportAudience()
    {
        _businessSearch.PlaceholderText = "Find a group...";
        _businessSearch.AccessibleName = "Search access groups for new models";
        _businessSearch.TextChanged += (_, _) => FilterBusinesses();
        _business.AccessibleName = "Who can wear the new item?";
        var picker = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 3, Margin = new Padding(5, 2, 5, 0) };
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 244));
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 176));
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 176));
        picker.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        picker.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        picker.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var pickerTitle = CreateLabel("Who can wear the new item?", 10, AccentLight, FontStyle.Bold);
        picker.Controls.Add(pickerTitle, 0, 0);
        picker.SetColumnSpan(pickerTitle, 4);
        _businessSearch.Dock = _business.Dock = DockStyle.Fill;
        _business.DropDownWidth = 460;
        picker.Controls.Add(_businessSearch, 0, 1);
        picker.Controls.Add(_business, 1, 1);
        _combineBlacklist.AccessibleDescription = "Allow multiple groups to wear the new model or copy.";
        _refreshBusinesses.AccessibleDescription = "Reload available group and business names.";
        picker.Controls.Add(_combineBlacklist, 2, 1);
        picker.Controls.Add(_refreshBusinesses, 3, 1);
        var note = CreateLabel("Applies when adding a model or copying one. Nothing changes until you confirm. New texture variants choose their own access.", 10, TextMuted);
        picker.Controls.Add(note, 0, 2);
        picker.SetColumnSpan(note, 4);
        return picker;
    }
    private Control BuildKeepBackups()
    {
        var checkbox = new CheckBox
        {
            Text = "Keep local backups", Checked = ImportDirectories.KeepLocalBackups,
            ForeColor = AccentLight
        };
        checkbox.CheckedChanged += (_, _) => ImportDirectories.KeepLocalBackups = checkbox.Checked;
        return checkbox;
    }

    private Control BuildQualityCard()
    {
        _repoActions.Add(_scanQuality);
        return BuildActionPanel(
            (_scanQuality, "Find model and texture warnings throughout the scanned repository."),
            (_exportQuality, "Save a CSV of the currently visible audit results, respecting filters."),
            (_generateLods, "Compare simplified distance models before applying changes to the selected YDD."),
            (_optimizeExternal, "Review a loose YDD and export a copy instead of editing the source."));
    }

    private Control BuildStoreCard()
    {
        var batch = CreateButton("Export batch previews...", (_, _) =>
        {
            if (!Directory.Exists(_rootPath.Text.Trim())) { ShowError("Select the EUP source directory first."); return; }
            using var dialog = new PreviewExportDialog(_rootPath.Text.Trim());
            dialog.ShowDialog(this);
        }, true);
        _repoActions.AddRange([batch, _blacklistExport]);
        return BuildActionPanel(
            (_blacklistExport, "Browse a group's clothing, save a folder or ZIP, and reimport edited files."),
            (batch, "Render product thumbnails in bulk, with optional store upload."));
    }
    private static Control BuildActionPanel(params (Control action, string hint)[] items)
    {
        int rowCount = (items.Length + 1) / 2;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = rowCount, Padding = new Padding(5, 2, 5, 0) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 216));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 216));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int row = 0; row < rowCount; row++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ActionRowHeight));
        for (int i = 0; i < items.Length; i++)
        {
            var (action, hint) = items[i];
            action.Dock = DockStyle.Fill;
            action.Margin = new Padding(3, 2, 6, 2);
            action.AccessibleDescription = hint;
            int column = i % 2 * 2;
            layout.Controls.Add(action, column, i / 2);
            Label help = CreateLabel(hint, 10, TextMuted);
            layout.Controls.Add(help, column + 1, i / 2);
        }
        return layout;
    }
    private Control BuildSearchCard()
    {
        var card = new BlrpCard(CardTop, CardBottom, Accent) { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(10, 4, 10, 4) };
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 59));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 41));
        split.Controls.Add(BuildNumberSearch(), 0, 0);
        split.Controls.Add(BuildFileSearch(), 1, 0);
        card.Controls.Add(split);
        return card;
    }

    private Control BuildNumberSearch()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(0, 0, 16, 0), ColumnCount = 3, RowCount = 6, Margin = Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heading = CreateLabel("Find by in-game clothing number", 10, TextPrimary, FontStyle.Bold);
        panel.Controls.Add(heading, 0, 0);
        panel.SetColumnSpan(heading, 3);
        panel.Controls.Add(CreateLabel("Gender", 10, TextMuted, FontStyle.Bold), 0, 1);
        panel.Controls.Add(CreateLabel("Component", 10, TextMuted, FontStyle.Bold), 1, 1);
        panel.Controls.Add(CreateLabel("In-game #", 10, TextMuted, FontStyle.Bold), 2, 1);
        _gender.Dock = DockStyle.Fill;
        _component.Dock = DockStyle.Fill;
        _component.DropDownWidth = 320;
        _clothingNumber.Dock = DockStyle.Fill;
        panel.Controls.Add(_gender, 0, 2);
        panel.Controls.Add(_component, 1, 2);
        panel.Controls.Add(_clothingNumber, 2, 2);
        var locate = CreateButton("Find by number", async (_, _) => await LocateNumberAsync(), true);
        locate.Dock = DockStyle.Top;
        locate.Height = 39;
        panel.Controls.Add(locate, 0, 3);
        panel.SetColumnSpan(locate, 2);
        var advanced = CreateButton("Advanced numbering…", EditNumbering);
        advanced.AccessibleDescription = "Review or override the first custom clothing number for this gender and category.";
        panel.Controls.Add(advanced, 2, 3);
        _repoActions.Add(locate);
        _gender.AccessibleName = "Gender";
        _component.AccessibleName = "Clothing component or prop";
        _clothingNumber.AccessibleName = "In-game clothing number";
        panel.Controls.Add(_firstCustomHint, 0, 4);
        panel.SetColumnSpan(_firstCustomHint, 3);
        var note = CreateLabel("Lower numbers search Rockstar components, not props.", 10, TextMuted);
        panel.Controls.Add(note, 0, 5);
        panel.SetColumnSpan(note, 3);
        return panel;
    }

    private Control BuildFileSearch()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(16, 0, 0, 0), ColumnCount = 2, RowCount = 5 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 137));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heading = CreateLabel("Find exact copies of a model file", 10, TextPrimary, FontStyle.Bold);
        panel.Controls.Add(heading, 0, 0);
        panel.SetColumnSpan(heading, 2);
        var hint = CreateLabel("Source YDD file", 10, TextMuted, FontStyle.Bold);
        panel.Controls.Add(hint, 0, 1);
        panel.SetColumnSpan(hint, 2);
        _manualFile.Dock = DockStyle.Fill;
        _manualFile.ReadOnly = true;
        panel.Controls.Add(_manualFile, 0, 2);
        panel.Controls.Add(CreateButton("Choose YDD…", BrowseYdd), 1, 2);
        var locate = CreateButton("Find exact model copies", async (_, _) => await LocateDuplicatesAsync(), true);
        locate.Dock = DockStyle.Top;
        locate.Height = 39;
        panel.Controls.Add(locate, 0, 3);
        panel.SetColumnSpan(locate, 2);
        _repoActions.Add(locate);
        _manualFile.AccessibleName = "Source YDD file";
        var note = CreateLabel("Matches identical YDDs, not similar models or textures.", 10, TextMuted);
        panel.Controls.Add(note, 0, 4);
        panel.SetColumnSpan(note, 2);
        return panel;
    }

    private Control BuildResultsCard()
    {
        var card = new BlrpCard(CardTop, CardBottom, Accent)
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 6), Padding = new Padding(10, 7, 10, 5)
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        layout.RowStyles.Add(_qualityFilterRow);
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 77));

        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, RowCount = 1, Margin = Padding.Empty };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Button[] resultActions = [_previewItem, _openPreview, _extractBaseFiles, _copyResultPath, _openResultPath];
        foreach (Button action in resultActions)
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, TextRenderer.MeasureText(action.Text, action.Font).Width + 24));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        actions.Controls.Add(CreateLabel("Results / selected item", 10, TextPrimary, FontStyle.Bold), 0, 0);
        actions.Controls.Add(_previewItem, 1, 0);
        actions.Controls.Add(_openPreview, 2, 0);
        _extractBaseFiles.AccessibleDescription = "Save the selected model and matching textures as one ZIP, without changing the source. Rockstar files are copies only.";
        actions.Controls.Add(_extractBaseFiles, 3, 0);
        actions.Controls.Add(_copyResultPath, 4, 0);
        actions.Controls.Add(_openResultPath, 5, 0);
        _resultCount.TextAlign = ContentAlignment.MiddleRight;
        actions.Controls.Add(_resultCount, 6, 0);
        layout.Controls.Add(actions, 0, 0);
        var hint = CreateLabel("Double-click a custom model to preview it. Export makes a ZIP copy without changing the source.", 10, TextMuted);
        layout.Controls.Add(hint, 0, 1);

        ConfigureGrid();
        layout.Controls.Add(BuildQualityFilters(), 0, 2);
        layout.Controls.Add(_results, 0, 3);
        layout.Controls.Add(BuildOutfitBar(), 0, 4);
        card.Controls.Add(layout);
        return card;
    }
    private Control BuildQualityFilters()
    {
        TableLayoutPanel layout = _qualityFilters;
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
        layout.Controls.Add(CreateLabel("Gender", 10, TextMuted, FontStyle.Bold), 0, 0);
        layout.Controls.Add(_qualityGender, 1, 0);
        layout.Controls.Add(CreateLabel("Component", 10, TextMuted, FontStyle.Bold), 2, 0);
        layout.Controls.Add(_qualityComponent, 3, 0);
        layout.Controls.Add(CreateLabel("Add-on", 10, TextMuted, FontStyle.Bold), 4, 0);
        layout.Controls.Add(_qualityPack, 5, 0);
        layout.Controls.Add(CreateButton("CLEAR FILTERS", (_, _) => ClearQualityFilters()), 6, 0);
        foreach (ComboBox filter in new[] { _qualityGender, _qualityComponent, _qualityPack })
        {
            filter.Dock = DockStyle.Fill;
            filter.SelectedIndexChanged += (_, _) => FilterQualityResults();
        }
        return layout;
    }

    private Control BuildOutfitBar()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            ColumnCount = 4,
            RowCount = 2,
            Padding = new Padding(0, 6, 0, 0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 143));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 101));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heading = CreateLabel("Outfit preview only  /  One item per slot, one gender. Adding the same slot replaces it in this list.", 10, AccentLight, FontStyle.Bold);
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 4);

        _outfitItems.Dock = DockStyle.Fill;
        _outfitItems.BackColor = Color.FromArgb(20, 20, 40);
        _outfitItems.ForeColor = TextPrimary;
        _outfitItems.BorderStyle = BorderStyle.FixedSingle;
        _outfitItems.Font = new Font("Segoe UI", 11F);
        _outfitItems.IntegralHeight = false;
        _outfitItems.HorizontalScrollbar = true;
        _outfitItems.SelectedIndexChanged += (_, _) => _removeOutfitItem.Enabled = _outfitItems.SelectedIndex >= 0;
        layout.Controls.Add(_outfitItems, 0, 1);
        layout.Controls.Add(_previewOutfit, 1, 1);
        layout.Controls.Add(_removeOutfitItem, 2, 1);
        layout.Controls.Add(_clearOutfit, 3, 1);
        return layout;
    }

    private Control BuildStatusBar()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, ColumnCount = 2, RowCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        layout.Controls.Add(_status, 0, 0);
        _progress.Dock = DockStyle.Fill;
        _progress.Margin = new Padding(0, 9, 0, 9);
        layout.Controls.Add(_progress, 1, 0);
        return layout;
    }
    private void ConfigureGrid()
    {
        _results.Dock = DockStyle.Fill;
        _results.BackgroundColor = Color.FromArgb(14, 14, 30);
        _results.BorderStyle = BorderStyle.None;
        _results.EnableHeadersVisualStyles = false;
        _results.ScrollBars = ScrollBars.Both;
        _results.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = InputBackground,
            ForeColor = AccentLight,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            SelectionBackColor = InputBackground,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            WrapMode = DataGridViewTriState.False
        };
        _results.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(20, 20, 40),
            ForeColor = TextPrimary,
            SelectionBackColor = Color.FromArgb(65, 105, 180),
            SelectionForeColor = Color.White,
            Font = new Font("Segoe UI", 11F)
        };
        _results.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(25, 25, 50);
        _results.GridColor = Color.FromArgb(65, 80, 130);
        _results.RowHeadersVisible = false;
        _results.AllowUserToAddRows = false;
        _results.AllowUserToDeleteRows = false;
        _results.AllowUserToResizeRows = false;
        _results.ReadOnly = true;
        _results.MultiSelect = false;
        _results.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _results.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        _results.ColumnHeadersHeight = 32;
        _results.RowTemplate.Height = 33;

        _results.Columns.Add("Gender", "Gender");
        _results.Columns.Add("Slot", "Slot");
        _results.Columns.Add("Component", "Component");
        _results.Columns.Add("Global", "Clothing #");
        _results.Columns.Add("Pack", "Pack");
        _results.Columns.Add("Relative", "Pack index");
        _results.Columns.Add("Textures", "Textures");
        _results.Columns.Add("Polygons", "High polys");
        _results.Columns.Add("Quality", "Quality check");
        _results.Columns.Add("Git", "Git");
        _results.Columns.Add("File", "Model file");
        _results.Columns[0].Width = 76;
        _results.Columns[1].Width = 76;
        _results.Columns[2].Width = 150;
        _results.Columns[3].Width = 98;
        _results.Columns[4].Width = 56;
        _results.Columns[5].Width = 76;
        _results.Columns[6].Width = 76;
        _results.Columns[7].Width = 90;
        _results.Columns[7].ValueType = typeof(long);
        _results.Columns[7].DefaultCellStyle.Format = "N0";
        _results.Columns[7].DefaultCellStyle.NullValue = "—";
        _results.Columns[8].Width = 190;
        _results.Columns[9].Width = 72;
        _results.Columns[10].MinimumWidth = 205;
        _results.Columns[10].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        string[] columnHelp = [
            "Male or female freemode body.", "GTA clothing or prop slot.", "Asset category code.",
            "The clothing number you select in-game.", "Add-on pack number; R* means Rockstar.",
            "Drawable index within the pack.", "Number of matching YTD texture files.",
            "Polygon count of the high-detail model.", "Hover on a result for warning details.",
            "Last committed change to the model; hover for details.", "Path relative to the scanned repository; hover for full path."
        ];
        for (int i = 0; i < columnHelp.Length; i++)
        {
            DataGridViewColumn column = _results.Columns[i];
            int headerWidth = TextRenderer.MeasureText(column.HeaderText, _results.ColumnHeadersDefaultCellStyle.Font).Width + 28;
            column.MinimumWidth = Math.Max(column.MinimumWidth, headerWidth);
            if (column.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill)
                column.Width = Math.Max(column.Width, column.MinimumWidth);
            column.ToolTipText = columnHelp[i];
        }
    }

    internal static bool LayoutSelfTest()
    {
        using var form = new MainForm(initialiseWorkspace: false) { ShowInTaskbar = false, Opacity = 0 };
        form.Show();
        var page = (TableLayoutPanel)form.Controls[0];
        Control statusBar = page.GetControlFromPosition(0, 4)!;
        form._results.Rows.Add("Fixture");
        DataGridViewCell fixtureCell = form._results.Rows[0].Cells[0];
        form._results.CurrentCell = fixtureCell;
        form._outfitItems.Items.Add("Fixture outfit item");
        form._outfitItems.SelectedIndex = 0;
        Control import = form._taskViewports[1];
        Control store = form._taskViewports[3];
        if (new Control[] { form._business, form._businessSearch, form._combineBlacklist, form._refreshBusinesses, form._blacklistDrawable }
                .Any(control => !import.Contains(control)) || !store.Contains(form._blacklistExport))
        {
            Console.Error.WriteLine("Access controls belong under Import & Edit; blacklist bundles belong under Store Tools.");
            return false;
        }
        foreach (Size size in new[] { new Size(1014, 701), new Size(1220, 860), new Size(2048, 1113) })
        {
            form.ClientSize = size;
            form.PerformLayout();
            foreach (Button action in new[] { form._previewItem, form._openPreview, form._extractBaseFiles, form._copyResultPath, form._openResultPath })
            {
                if (action.ClientSize.Width < TextRenderer.MeasureText(action.Text, action.Font).Width + 10)
                {
                    Console.Error.WriteLine($"Results toolbar: {action.Text} does not fit at {size} ({action.ClientSize}).");
                    return false;
                }
            }
            Rectangle resultsBounds = form._results.RectangleToScreen(form._results.ClientRectangle);
            Rectangle outfitBounds = form._outfitItems.RectangleToScreen(form._outfitItems.ClientRectangle);
            Rectangle statusBounds = statusBar.RectangleToScreen(statusBar.ClientRectangle);
            foreach (int tabIndex in new[] { 0, 3, 2, 1, 0 })
            {
                Button tab = form._taskButtons[tabIndex];
                tab.PerformClick();
                Application.DoEvents();
                var viewport = form._taskViewports[tabIndex];
                if (!viewport.Visible || form._taskViewports.Count(item => item.Visible) != 1 ||
                    form._results.CurrentCell != fixtureCell || form._outfitItems.SelectedIndex != 0 ||
                    resultsBounds != form._results.RectangleToScreen(form._results.ClientRectangle) ||
                    outfitBounds != form._outfitItems.RectangleToScreen(form._outfitItems.ClientRectangle) ||
                    statusBounds != statusBar.RectangleToScreen(statusBar.ClientRectangle))
                {
                    Console.Error.WriteLine($"{tab.Text}: task navigation changed the persistent layout or selection at {size}.");
                    return false;
                }
                foreach (var control in Descendants(viewport).Where(control => control is Button or TextBox or ComboBox or NumericUpDown or CheckBox))
                {
                    if (!FitsThroughAncestors(control, viewport) && size.Height < 800)
                    {
                        viewport.ScrollControlIntoView(control);
                        Application.DoEvents();
                    }
                    if (!FitsThroughAncestors(control, viewport))
                    {
                        Console.Error.WriteLine($"{tab.Text}: {control.Text} clips at {size} ({control.Bounds}); viewport {viewport.ClientSize}.");
                        return false;
                    }
                    if (control is Button button)
                    {
                        int textWidth = TextRenderer.MeasureText(button.Text, button.Font).Width;
                        if (button.ClientSize.Width < textWidth + 8 || button.ClientSize.Height < 29)
                        {
                            Console.Error.WriteLine($"{tab.Text}: {button.Text} does not fit its button at {size} ({button.ClientSize}).");
                            return false;
                        }
                    }
                }
                if (form._results.ClientSize.Height < form._results.ColumnHeadersHeight + 20)
                {
                    Console.Error.WriteLine($"{tab.Text}: result area is too short at {size} ({form._results.ClientSize}).");
                    return false;
                }
            }
        }
        foreach (DataGridViewColumn column in form._results.Columns)
        {
            if (column.Width < TextRenderer.MeasureText(column.HeaderText, form._results.ColumnHeadersDefaultCellStyle.Font).Width + 24)
            {
                Console.Error.WriteLine($"Column {column.HeaderText} does not fit its heading.");
                return false;
            }
        }
        return true;

        static IEnumerable<Control> Descendants(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (Control nested in Descendants(child)) yield return nested;
            }
        }

        static bool FitsThroughAncestors(Control control, Control viewport)
        {
            Rectangle bounds = control.RectangleToScreen(control.ClientRectangle);
            for (Control? parent = control.Parent; parent != null; parent = parent.Parent)
            {
                if (!parent.RectangleToScreen(parent.ClientRectangle).Contains(bounds)) return false;
                if (parent == viewport) return true;
            }
            return false;
        }
    }
    private bool _operationActive;
    private readonly Dictionary<(string Root, Gender Gender, string Component), int> _lookupOffsets = new();

    private void WireEvents()
    {
        _rootPath.TextChanged += (_, _) => SourceFolderChanged();
        _gender.SelectedIndexChanged += (_, _) => SelectionChanged();
        _component.SelectedIndexChanged += (_, _) => SelectionChanged();
        _results.SelectionChanged += (_, _) => UpdateResultActions();
        _results.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _previewItem.Enabled) PreviewSelectedItem(null, EventArgs.Empty);
        };
        UpdateRepoActions();
    }

    private static string? CanonicalRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim())); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private bool IndexedRootIsCurrent() =>
        _catalog != null && string.Equals(CanonicalRoot(_rootPath.Text), CanonicalRoot(_catalog.RootPath), StringComparison.OrdinalIgnoreCase);

    private void SourceFolderChanged()
    {
        SelectionChanged();
        if (IndexedRootIsCurrent()) return;
        ClearIndexedResults();
        SetStatus("Source folder changed. Scan it before using repo actions.", false);
    }

    private void ClearIndexedResults()
    {
        _catalog = null;
        _gitHistory = new Dictionary<string, GitFileChange>(StringComparer.OrdinalIgnoreCase);
        _outfit.Clear();
        RefreshOutfit();
        ShowResults([]);
        UpdateRepoActions();
    }

    private void UpdateRepoActions()
    {
        bool idle = !_operationActive && !_progress.Active;
        bool indexed = idle && IndexedRootIsCurrent();
        foreach (Control control in _repoActions) control.Enabled = indexed;
        _rootPath.Enabled = idle;
        UpdateResultActions();
    }

    private IDisposable? BeginOperation(bool needsRepo = true)
    {
        if (_operationActive || _progress.Active || (needsRepo && !EnsureCatalog())) return null;
        _operationActive = true;
        UpdateRepoActions();
        return new OperationScope(this);
    }

    private sealed class OperationScope(MainForm form) : IDisposable
    {
        public void Dispose()
        {
            form._operationActive = false;
            form.UpdateRepoActions();
        }
    }

    private async Task ScanAsync()
    {
        string? root = CanonicalRoot(_rootPath.Text);
        if (root == null || !Directory.Exists(root))
        {
            ShowError("Choose an existing BadlandsRP_EUP folder first.");
            return;
        }
        using IDisposable? operation = BeginOperation(needsRepo: false);
        if (operation == null) return;
        ClearIndexedResults();
        SetBusy(true, $"Scanning clothing in {root}…");
        try
        {
            Task<ClothingCatalog> catalogTask = ClothingCatalog.LoadAsync(root);
            Task<IReadOnlyDictionary<string, GitFileChange>> gitTask = Task.Run(() => GitFileHistory.BuildIndex(root));
            await Task.WhenAll(catalogTask, gitTask);
            if (!string.Equals(root, CanonicalRoot(_rootPath.Text), StringComparison.OrdinalIgnoreCase)) return;
            _catalog = await catalogTask;
            _gitHistory = await gitTask;
            ImportDirectories.RememberWorkspace(root);
            PopulateBusinesses(BuildBlacklistOptions(BusinessDirectory.LoadCached()));
            SetStatus($"READY  /  {_catalog.FileCount:N0} COMPILED YDD FILES INDEXED", false);
        }
        catch (Exception exception)
        {
            _catalog = null;
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task<bool> ReloadAfterWriteAsync(string root)
    {
        try
        {
            _catalog = await ClothingCatalog.LoadAsync(root);
            return true;
        }
        catch (Exception exception)
        {
            ClearIndexedResults();
            ShowError($"The files were saved, but the clothing list could not refresh. Scan the folder again before making further changes.\n\n{exception.Message}");
            return false;
        }
    }

    private async Task RefreshBusinessesAsync(bool reportErrors)
    {
        _refreshBusinesses.Enabled = false;
        try
        {
            IReadOnlyList<string> names = BuildBlacklistOptions(await BusinessDirectory.RefreshAsync());

            PopulateBusinesses(names);
            if (reportErrors)
            {
                SetStatus($"BLACKLIST OPTIONS REFRESHED / {names.Count} AVAILABLE", false);
            }
        }
        catch (Exception exception)
        {
            PopulateBusinesses(BuildBlacklistOptions(BusinessDirectory.LoadCached()));
            if (reportErrors)
            {
                ShowError(exception.Message);
            }
        }
        finally
        {
            _refreshBusinesses.Enabled = true;
        }
    }

    private async Task ScanQualityAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;

        ClothingCatalog catalog = _catalog!;
        SetBusy(true, $"CHECKING {catalog.FileCount:N0} MODELS FOR QC WARNINGS...");
        try
        {
            IReadOnlyList<(ClothingEntry Entry, ClothingModelQuality Quality)> report =
                await catalog.CreateQualityReportAsync();
            ShowResults(
                report.Select(item => item.Entry),
                report.ToDictionary(item => item.Entry.FilePath, item => item.Quality, StringComparer.OrdinalIgnoreCase));
            SetStatus(
                report.Count == 0 ? "REPO QC PASSED  /  NO MODEL WARNINGS" : $"REPO QC FOUND {report.Count:N0} MODEL{(report.Count == 1 ? string.Empty : "S")} TO REVIEW",
                report.Count > 0);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ExportQualityCsv(object? sender, EventArgs e)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export clothing QC results",
            Filter = "CSV file (*.csv)|*.csv",
            FileName = $"clothing-qc-{DateTime.Now:yyyy-MM-dd}.csv",
            AddExtension = true,
            DefaultExt = "csv"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string[] headers = [.. _results.Columns.Cast<DataGridViewColumn>().Select(column => column.HeaderText), "QC DETAILS", "GIT DETAILS", "FULL PATH"];
        var lines = new List<string> { string.Join(',', headers.Select(CsvCell)) };
        DataGridViewRow[] rows = _results.Rows.Cast<DataGridViewRow>().Where(row => row.Visible).ToArray();
        lines.AddRange(rows.Select(row => string.Join(',',
            row.Cells.Cast<DataGridViewCell>().Select(cell => CsvCell(cell.Value?.ToString() ?? string.Empty))
                .Concat([CsvCell(row.Cells[8].ToolTipText), CsvCell(row.Cells[9].ToolTipText), CsvCell((row.Tag as ClothingEntry)?.FilePath ?? string.Empty)]))));
        File.WriteAllLines(dialog.FileName, lines, new UTF8Encoding(true));
        SetStatus($"EXPORTED {rows.Length:N0} QC RESULT{(rows.Length == 1 ? string.Empty : "S")} TO {dialog.FileName}", false);
    }

    internal static string CsvCell(string value) => $"\"{value.Replace("\"", "\"\"")}\"";

    private async Task GenerateLodsAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        ClothingEntry? entry = SelectedResult();
        if (entry == null || !File.Exists(entry.FilePath)) return;
        if (!Path.GetExtension(entry.FilePath).Equals(".ydd", StringComparison.OrdinalIgnoreCase))
        {
            ShowError("Automatic LOD generation currently supports clothing YDD files only.");
            return;
        }
        bool ownsCloth;
        ClothingCatalog catalog = _catalog!;
        string root = catalog.RootPath;
        try { ownsCloth = ClothingImporter.OwnsCloth(root, entry); }
        catch (Exception exception) { ShowError(exception.Message); return; }

        using var dialog = new LodReviewDialog(
            entry.FilePath,
            root,
            ownsCloth,
            catalog.FindPreviewTexture(entry));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        SetBusy(true, "REFRESHING CLOTHING AFTER OPTIMISATION...");
        try
        {
            ClothingEntry refreshed = catalog.RefreshModel(entry.FilePath);
            ClothingModelQuality quality = await Task.Run(() => catalog.InspectQuality(refreshed));
            RefreshResultQuality(refreshed, quality);
            SetStatus("REVIEWED OPTIMISATION APPLIED" + BackupStatus(dialog.BackupPath), false);
        }
        catch (Exception exception)
        {
            ShowError($"The optimisation was applied, but refreshing its QC result failed: {exception.Message}");
        }
        finally { SetBusy(false); }
    }

    private async Task OptimizeExternalAsync()
    {
        using IDisposable? operation = BeginOperation(needsRepo: false);
        if (operation == null) return;
        using var modelDialog = new OpenFileDialog
        {
            Title = "Select a clothing YDD to optimise before import",
            Filter = "Drawable dictionary (*.ydd)|*.ydd",
            CheckFileExists = true,
            InitialDirectory = Directory.Exists(_rootPath.Text.Trim()) ? _rootPath.Text.Trim() : @"D:\"
        };
        if (ImportDirectories.Show(modelDialog, this) != DialogResult.OK) return;

        string? texture = ClothingLodGenerator.FindSiblingTextures(modelDialog.FileName).FirstOrDefault();
        using var dialog = new LodReviewDialog(
            modelDialog.FileName,
            Path.GetDirectoryName(modelDialog.FileName)!,
            false,
            texture,
            exportMode: true);
        if (dialog.ShowDialog(this) == DialogResult.OK)
            SetStatus(dialog.BackupPath ?? "EXTERNAL OPTIMISATION EXPORTED", false);
        await Task.CompletedTask;
    }

    private IReadOnlyList<string> BuildBlacklistOptions(IEnumerable<string> panelBusinesses) =>
        BusinessDirectory.Normalize(panelBusinesses
            .Concat(CommonBlacklistGroups)
            .Concat(ClothingBlacklist.GetRestrictionNames(_rootPath.Text.Trim())));

    private void CombineBlacklistGroups()
    {
        string? combined = BlacklistGroupPicker.Pick(
            this,
            _business.Items.Cast<string>().Skip(1),
            SelectedBusiness);
        if (combined == null)
        {
            return;
        }
        int index = _business.FindStringExact(combined);
        _business.SelectedIndex = index >= 0 ? index : _business.Items.Add(combined);
    }

    private async Task OpenBlacklistExportAsync()
    {
        using (IDisposable? operation = BeginOperation())
        {
            if (operation == null) return;
            using var dialog = new BlacklistBundleDialog(
                _catalog!.RootPath,
                _catalog,
                _business.Items.Cast<string>().Skip(1),
                SelectedBusiness);
            dialog.ShowDialog(this);
            if (!dialog.Imported) return;
        }
        await ScanAsync();
    }

    private void PopulateBusinesses(IReadOnlyList<string> names)
    {
        _businessOptions = names;
        FilterBusinesses();
    }

    private void FilterBusinesses()
    {
        string? selected = SelectedBusiness;
        _business.BeginUpdate();
        _business.Items.Clear();
        _business.Items.Add(NoBlacklistBusiness);
        _business.Items.AddRange(BlacklistGroupPicker.Filter(_businessOptions, _businessSearch.Text, selected).Cast<object>().ToArray());
        _business.SelectedIndex = selected == null ? 0 : _business.FindStringExact(selected);
        if (_business.SelectedIndex < 0)
        {
            _business.SelectedIndex = 0;
        }
        _business.EndUpdate();
    }

    private async Task ImportModelAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        string root = _catalog!.RootPath;
        if (SelectedComponent is not { } component)
        {
            ShowError("Select a clothing component first.");
            return;
        }
        using var modelDialog = new OpenFileDialog
        {
            Title = $"Select the new {SelectedGender.ToString().ToLowerInvariant()} {component.Code.ToUpperInvariant()} model",
            Filter = "Compiled model (*.ydd;*.ydr)|*.ydd;*.ydr",
            CheckFileExists = true,
            InitialDirectory = Directory.Exists(root) ? root : @"D:\"
        };
        if (ImportDirectories.Show(modelDialog, this) != DialogResult.OK)
        {
            return;
        }

        using var textureDialog = new OpenFileDialog
        {
            Title = component.IsProp
                ? "Select every YTD texture for this prop"
                : "Select every YTD texture for this model (race/variant names are detected automatically)",
            Filter = "Texture dictionaries (*.ytd)|*.ytd",
            CheckFileExists = true,
            Multiselect = true,
            InitialDirectory = Path.GetDirectoryName(modelDialog.FileName)
        };
        if (ImportDirectories.Show(textureDialog, this, texture: true) != DialogResult.OK)
        {
            return;
        }

        bool? hasSkinChoice = component.IsProp ? false : ChooseHasSkin(modelDialog.FileName);
        if (hasSkinChoice == null) return;
        bool hasSkin = hasSkinChoice.Value;

        try
        {
            IReadOnlyList<ClothingImportPlan> plans = ClothingImporter.CreatePlans(
                root,
                SelectedGender,
                component,
                modelDialog.FileName,
                textureDialog.FileNames,
                hasSkin);
            using var targetDialog = new ImportTargetDialog(plans);
            if (targetDialog.ShowDialog(this) != DialogResult.OK || targetDialog.SelectedPlan is not { } plan)
            {
                return;
            }

            string? business = SelectedBusiness;
            SetBusy(true, "IMPORTING MODEL, TEXTURES AND YMT ENTRY...");
            plan = plan with { OptimizeTextures = _optimizeImportedTextures.Checked };
            await Task.Run(() => ClothingImporter.Import(plan));
            string? blacklistError = business == null ? null : await TryBlacklistAsync(() =>
                ClothingBlacklist.AddDrawable(root, plan.Gender, plan.Component, plan.GlobalIndex, business));
            if (!await ReloadAfterWriteAsync(root))
            {
                ShowBlacklistWarning(blacklistError);
                return;
            }
            _clothingNumber.Value = Math.Min(_clothingNumber.Maximum, plan.GlobalIndex);
            ClothingEntry? imported = _catalog.FindByGlobalIndex(
                plan.Gender,
                plan.Component,
                plan.GlobalIndex,
                plan.Component.DefaultOffset(plan.Gender));
            ShowResults(imported == null ? [] : [imported]);
            SetStatus(
                $"IMPORTED {(component.IsProp ? "PROP" : "CLOTHING")} #{plan.GlobalIndex} / ADDON {plan.Pack} / {plan.RemainingSlots} YMT SLOTS REMAIN" +
                BlacklistStatus(business, blacklistError),
                plan.CountAfterImport >= 120 || blacklistError != null);
            ShowBlacklistWarning(blacklistError);
            ShowTextureWarnings();
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ImportTextureAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        string root = _catalog!.RootPath;

        ClothingEntry? target = _results.SelectedRows.Count == 1
            ? _results.SelectedRows[0].Tag as ClothingEntry
            : null;
        if (target == null)
        {
            if (SelectedComponent is not { } component)
            {
                ShowError("Select a clothing or prop model first.");
                return;
            }
            target = _catalog!.FindByGlobalIndex(
                SelectedGender,
                component,
                decimal.ToInt32(_clothingNumber.Value),
                component.DefaultOffset(SelectedGender));
        }
        if (target == null || !File.Exists(target.FilePath))
        {
            ShowError("The entered clothing number is not a custom EUP model. Locate or select a custom YDD first.");
            return;
        }

        using var textureDialog = new OpenFileDialog
        {
            Title = $"Select one or more new textures for {Path.GetFileName(target.FilePath)}",
            Filter = "Texture dictionaries (*.ytd)|*.ytd",
            CheckFileExists = true,
            Multiselect = true,
            InitialDirectory = Path.GetDirectoryName(target.FilePath)
        };
        if (ImportDirectories.Show(textureDialog, this, texture: true) != DialogResult.OK)
        {
            return;
        }

        try
        {
            int globalIndex = _catalog!.GetGlobalIndex(target, target.Component.DefaultOffset(target.Gender));
            if (!ConfirmRepoWrite(
                    "Add texture variants",
                    DescribeTarget(target) +
                    $"\n\nAppend {textureDialog.FileNames.Length} texture(s) and update addon metadata. The model and existing textures stay in place. Review access for the new textures next."))
                return;
            string? drawableRestriction = ClothingBlacklist.GetDrawableRestriction(
                root,
                target.Gender,
                target.Component,
                globalIndex);
            using var assignmentsDialog = new TextureBlacklistDialog(
                textureDialog.FileNames,
                target.TextureCount,
                _business.Items.Cast<string>().Skip(1).ToArray(),
                drawableRestriction,
                _optimizeImportedTextures.Checked);
            if (assignmentsDialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            IReadOnlyList<TextureBlacklistAssignment> assignments = assignmentsDialog.Assignments;

            SetBusy(true, $"IMPORTING {textureDialog.FileNames.Length} TEXTURE{(textureDialog.FileNames.Length == 1 ? string.Empty : "S")} AND UPDATING YMT...");
            IReadOnlyList<ClothingTextureImportResult> results;
            string? partialFailure = null;
            try
            {
                results = await Task.Run(() =>
                    ClothingImporter.ImportTextures(root, target, textureDialog.FileNames, assignmentsDialog.OptimizeCompression));
            }
            catch (ClothingTextureBatchException exception) when (exception.Completed.Count > 0)
            {
                results = exception.Completed;
                partialFailure = exception.Message;
            }
            var blacklistErrors = new string?[results.Count];
            for (int index = 0; index < results.Count; index++)
            {
                string? business = assignments[index].Business;
                if (business != null)
                {
                    ClothingTextureImportResult result = results[index];
                    blacklistErrors[index] = await TryBlacklistAsync(() => ClothingBlacklist.AddTexture(
                        root,
                        target.Gender,
                        target.Component,
                        globalIndex,
                        result.TextureCount - 1,
                        business));
                }
            }
            string? blacklistError = blacklistErrors.Any(error => error != null)
                ? string.Join("\n", blacklistErrors.Where(error => error != null))
                : null;
            int requestedBlacklists = assignments.Take(results.Count).Count(assignment => assignment.Business != null);
            ClothingTextureImportResult lastResult = results[^1];
            if (!await ReloadAfterWriteAsync(root))
            {
                ShowTextureImportSummary(results, assignments, blacklistErrors, drawableRestriction, partialFailure);
                return;
            }
            ClothingEntry? refreshed = _catalog.FindByGlobalIndex(
                target.Gender,
                target.Component,
                globalIndex,
                target.Component.DefaultOffset(target.Gender));
            ShowResults(refreshed == null ? [] : [refreshed]);
            SetStatus(
                $"Imported {results.Count} of {assignments.Count} textures. {lastResult.TextureCount} now on this item." +
                (requestedBlacklists == 0
                    ? string.Empty
                    : blacklistError == null ? $" / {requestedBlacklists} BLACKLISTED" : " / BLACKLIST FAILED"),
                blacklistError != null || partialFailure != null);
            ShowTextureImportSummary(results, assignments, blacklistErrors, drawableRestriction, partialFailure);
            ShowTextureWarnings();
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ReplaceTextureAsync()
    {
        if (!_replaceTexture.Enabled || SelectedResult() is not { } item) return;
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        ClothingCatalog catalog = _catalog!;
        try
        {
            IReadOnlyList<string> variants = catalog.FindTextures(item);
            if (variants.Count == 0)
            {
                ShowError("No separate YTD variants are available for this item. Embedded model textures cannot be replaced here.");
                return;
            }

            using var source = new OpenFileDialog
            {
                Title = "Select one or more edited YTDs for the selected item",
                Filter = "Texture dictionaries (*.ytd)|*.ytd",
                CheckFileExists = true,
                Multiselect = true,
                InitialDirectory = Path.GetDirectoryName(item.FilePath)
            };
            if (ImportDirectories.Show(source, this, texture: true) != DialogResult.OK) return;
            IReadOnlyList<(string Target, string Source)> pairs;
            if (source.FileNames.Length == 1)
            {
                string? oldPath = PickTextureVariant(item, variants);
                if (oldPath == null) return;
                pairs = [(oldPath, source.FileName)];
            }
            else pairs = ClothingImporter.MatchTextureVariants(catalog, item, source.FileNames);

            bool optimize = _optimizeImportedTextures.Checked;
            SetBusy(true, $"Preparing {pairs.Count} texture replacement(s)...");
            TextureReplacementPlan plan = await Task.Run(() => ClothingImporter.PrepareTextureReplacements(catalog, item, pairs, optimize));
            using var review = new TextureReplacementDialog(plan, DescribeTarget(item));
            if (review.ShowDialog(this) != DialogResult.OK) return;
            SetBusy(true, $"Applying {pairs.Count} reviewed texture replacement(s)...");
            string backup = await Task.Run(() => ClothingImporter.ApplyTextureReplacements(catalog, plan));
            try
            {
                ClothingModelQuality quality = await Task.Run(() => catalog.InspectQuality(item));
                RefreshResultQuality(item, quality);
            }
            catch (Exception error)
            {
                ShowError($"The textures were replaced, but their QC could not refresh. Recovery copy:\n{backup}\n\n{error.Message}");
                return;
            }

            SetStatus($"Replaced {pairs.Count} texture variant(s)." + BackupStatus(backup), false);
            MessageBox.Show(this, $"Replaced {pairs.Count} texture variant(s).\n\nOriginal textures saved to:\n{backup}", "Textures replaced",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error) { ShowError(error.Message); }
        finally { SetBusy(false); }
    }

    private string? PickTextureVariant(ClothingEntry item, IReadOnlyList<string> variants)
    {
        using var dialog = new Form
        {
            Text = "Choose the exact texture to replace",
            StartPosition = FormStartPosition.CenterParent,
            MinimumSize = new Size(640, 340),
            ClientSize = new Size(755, 406),
            BackColor = BackgroundTop,
            ForeColor = TextPrimary,
            Font = Font,
            Padding = new Padding(20),
            ShowInTaskbar = false
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        layout.Controls.Add(CreateLabel(DescribeTarget(item), 10, TextPrimary, FontStyle.Bold), 0, 0);
        layout.Controls.Add(CreateLabel("Select the installed YTD by its filename. Only that file will change.", 10, TextMuted), 0, 1);
        var choices = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            BackColor = InputBackground,
            ForeColor = TextPrimary,
            AccessibleName = "Installed texture variant files"
        };
        choices.Items.AddRange(variants.Select(path =>
        {
            string name = Path.GetFileName(path);
            int delimiter = name.IndexOf('^');
            return (object)(delimiter < 0 ? name : $"{name[(delimiter + 1)..]}  [{name[..delimiter]}]");
        }).ToArray());
        layout.Controls.Add(choices, 0, 2);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var next = CreateButton("Review replacement...", (_, _) => dialog.DialogResult = DialogResult.OK, true);
        next.Width = 191;
        next.Enabled = false;
        choices.SelectedIndexChanged += (_, _) => next.Enabled = choices.SelectedIndex >= 0;
        var cancel = CreateButton("Cancel", (_, _) => dialog.DialogResult = DialogResult.Cancel);
        cancel.Width = 105;
        actions.Controls.Add(next);
        actions.Controls.Add(cancel);
        layout.Controls.Add(actions, 0, 3);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = next;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK && choices.SelectedIndex >= 0
            ? variants[choices.SelectedIndex]
            : null;
    }

    private async Task DuplicateIntoCategoryAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        if (_catalog == null || _results.SelectedRows.Count != 1 ||
            _results.SelectedRows[0].Tag is not ClothingEntry source)
        {
            ShowError("Select a custom clothing result first.");
            return;
        }

        ComponentDefinition? targetComponent = ChooseDuplicateCategory(source);
        if (targetComponent == null)
        {
            return;
        }

        try
        {
            IReadOnlyList<ClothingImportPlan> plans = ClothingImporter.CreateDuplicatePlans(
                _catalog.RootPath,
                source,
                targetComponent);
            using var targetDialog = new ImportTargetDialog(plans);
            if (targetDialog.ShowDialog(this) != DialogResult.OK || targetDialog.SelectedPlan is not { } plan)
            {
                return;
            }

            string? business = SelectedBusiness;
            SetBusy(true, $"DUPLICATING {source.Component.Code.ToUpperInvariant()} INTO {targetComponent.Code.ToUpperInvariant()}...");
            plan = plan with { OptimizeTextures = _optimizeImportedTextures.Checked };
            await Task.Run(() => ClothingImporter.Import(plan));
            string? blacklistError = business == null ? null : await TryBlacklistAsync(() =>
                ClothingBlacklist.AddDrawable(
                    plan.RootPath, plan.Gender, plan.Component, plan.GlobalIndex, business));
            if (!await ReloadAfterWriteAsync(plan.RootPath))
            {
                ShowBlacklistWarning(blacklistError);
                return;
            }
            _gender.SelectedItem = plan.Gender;
            _component.SelectedItem = targetComponent;
            _clothingNumber.Value = Math.Min(_clothingNumber.Maximum, plan.GlobalIndex);
            ClothingEntry? imported = _catalog.FindByGlobalIndex(
                plan.Gender,
                targetComponent,
                plan.GlobalIndex,
                targetComponent.DefaultOffset(plan.Gender));
            ShowResults(imported == null ? [] : [imported]);
            SetStatus(
                $"DUPLICATED INTO {targetComponent.Code.ToUpperInvariant()} #{plan.GlobalIndex} / ADDON {plan.Pack} / {plan.RemainingSlots} YMT SLOTS REMAIN" +
                BlacklistStatus(business, blacklistError),
                plan.CountAfterImport >= 120 || blacklistError != null);
            ShowBlacklistWarning(blacklistError);
            ShowTextureWarnings();
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ReplaceDrawableAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        if (_catalog == null || _results.SelectedRows.Count != 1 ||
            _results.SelectedRows[0].Tag is not ClothingEntry target)
        {
            ShowError("Select a custom clothing model first.");
            return;
        }

        if (target.Component.IsProp)
        {
            ShowError("Prop replacement is not supported yet. Select a component model.");
            return;
        }

        using var modelDialog = new OpenFileDialog
        {
            Title = $"Select the replacement model for {Path.GetFileName(target.FilePath)}",
            Filter = "Compiled model (*.ydd;*.ydr)|*.ydd;*.ydr",
            CheckFileExists = true,
            InitialDirectory = Path.GetDirectoryName(target.FilePath)
        };
        if (ImportDirectories.Show(modelDialog, this) != DialogResult.OK)
        {
            return;
        }

        using var textureDialog = new OpenFileDialog
        {
            Title = "Select every YTD texture for the replacement model",
            Filter = "Texture dictionaries (*.ytd)|*.ytd",
            CheckFileExists = true,
            Multiselect = true,
            InitialDirectory = Path.GetDirectoryName(modelDialog.FileName)
        };
        if (ImportDirectories.Show(textureDialog, this, texture: true) != DialogResult.OK)
        {
            return;
        }

        bool? hasSkinChoice = ChooseHasSkin(modelDialog.FileName);
        if (hasSkinChoice == null) return;
        bool hasSkin = hasSkinChoice.Value;

        int globalIndex = _catalog.GetGlobalIndex(target, target.Component.DefaultOffset(target.Gender));
        if (!ConfirmRepoWrite("Replace model and all textures",
                DescribeTarget(target) + $"\n\nReplace the model and {target.TextureCount} current texture(s) with " +
                $"{Path.GetFileName(modelDialog.FileName)} and {textureDialog.FileNames.Length} new texture(s). " +
                "Old variants not in the replacement are removed. The clothing number and access rules stay; check that any texture-specific rules still match the new order." +
                RecoveryHint()))
        {
            return;
        }

        try
        {
            SetBusy(true, $"REPLACING {target.Component.Code.ToUpperInvariant()} #{globalIndex}...");
            bool optimizeTextures = _optimizeImportedTextures.Checked;
            string? backupPath = await Task.Run(() => ClothingImporter.ReplaceClothing(
                _catalog.RootPath,
                target,
                modelDialog.FileName,
                textureDialog.FileNames,
                hasSkin,
                optimizeTextures));
            if (!await ReloadAfterWriteAsync(_catalog.RootPath)) return;
            ClothingEntry? refreshed = _catalog.FindByGlobalIndex(
                target.Gender,
                target.Component,
                globalIndex,
                target.Component.DefaultOffset(target.Gender));
            ShowResults(refreshed == null ? [] : [refreshed]);
            SetStatus($"REPLACED {target.Component.Code.ToUpperInvariant()} #{globalIndex} / {textureDialog.FileNames.Length} TEXTURES" +
                BackupStatus(backupPath), false);
            ShowTextureWarnings();
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task DeleteDrawableAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        if (_catalog == null || SelectedResult() is not { } target || _progress.Active) return;
        string root = _catalog.RootPath;
        int number = _catalog.GetGlobalIndex(target, target.Component.DefaultOffset(target.Gender));
        if (!ConfirmRepoWrite("Remove item and free its slot",
                DescribeTarget(target) + "\n\nRemove this slot's streamed files and update addon metadata. Other clothing numbers do not move. " +
                "The next import can reuse this number and will inherit any access rules still assigned to it." + RecoveryHint())) return;

        SetBusy(true, $"DELETING CLOTHING #{number}...");
        Enabled = false;
        try
        {
            string? backup = await Task.Run(() => ClothingImporter.DeleteClothing(root, target));
            if (!await ReloadAfterWriteAsync(root)) return;
            _outfit.RemoveAll(item => item == target || item.FilePath.Equals(target.FilePath, StringComparison.OrdinalIgnoreCase));
            RefreshOutfit();
            ShowResults([]);
            SetStatus($"DELETED #{number} / SLOT AVAILABLE FOR IMPORT" + BackupStatus(backup), false);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            Enabled = true;
            SetBusy(false);
        }
    }

    private async Task BlacklistDrawableAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        if (_catalog == null || SelectedResult() is not { } target || !File.Exists(target.FilePath) || _progress.Active) return;
        string root = _catalog.RootPath;
        int number = _catalog.GetGlobalIndex(target, target.Component.DefaultOffset(target.Gender));
        string? business = BlacklistGroupPicker.Pick(this, _businessOptions, SelectedBusiness,
            $"Blacklist {target.Gender} {target.Component.Label} #{number}");
        if (business == null) return;
        if (!ConfirmRepoWrite("Restrict item access", DescribeTarget(target) +
                $"\n\nRestrict the item and all its textures to: {business}. This changes repository access rules, not the model or texture files.")) return;
        SetBusy(true, $"Updating access rules for clothing #{number}…");
        try
        {
            await Task.Run(() => ClothingBlacklist.AddDrawable(root, target.Gender, target.Component, number, business));
            SetStatus($"BLACKLISTED #{number} / {business}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task EditYmtSettingsAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        if (_catalog == null || _results.SelectedRows.Count != 1 ||
            _results.SelectedRows[0].Tag is not ClothingEntry target || !File.Exists(target.FilePath))
        {
            ShowError("Select a custom clothing model first.");
            return;
        }

        YmtSettings currentSettings;
        try
        {
            currentSettings = await Task.Run(() => ClothingImporter.GetYmtSettings(_catalog.RootPath, target));
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
            return;
        }

        using var dialog = new Form
        {
            Text = "YMT settings",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(720, target.Component.Code is "feet" or "p_head" ? 610 : 520),
            BackColor = BackgroundTop,
            ForeColor = TextPrimary,
            Font = PickMonoFont(9F),
            Padding = new Padding(20)
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 245));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        int row = 0;

        var heading = CreateLabel(
            $"In-game settings / {target.Component.Code.ToUpperInvariant()}",
            13,
            TextPrimary,
            FontStyle.Bold);
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.Controls.Add(heading, 0, row);
        layout.SetColumnSpan(heading, 2);
        row++;

        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.Controls.Add(CreateLabel("AUDIO", 9, TextPrimary, FontStyle.Bold), 0, row);
        ComboBox audio = CreateComboBox();
        audio.Dock = DockStyle.Fill;
        audio.Items.AddRange(ClothingImporter.GetAudioOptions(target.Component).Cast<object>().ToArray());
        if (!audio.Items.Cast<string>().Contains(currentSettings.Audio, StringComparer.OrdinalIgnoreCase))
        {
            audio.Items.Insert(0, currentSettings.Audio);
        }
        audio.SelectedItem = currentSettings.Audio;
        layout.Controls.Add(audio, 1, row);
        row++;

        ComboBox? renderFlag = null;
        if (target.Component.IsProp)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.Controls.Add(CreateLabel("RENDER FLAG", 9, TextPrimary, FontStyle.Bold), 0, row);
            renderFlag = CreateComboBox();
            renderFlag.Dock = DockStyle.Fill;
            renderFlag.Items.AddRange(ClothingImporter.PropRenderFlags.Cast<object>().ToArray());
            renderFlag.SelectedItem = currentSettings.RenderFlag;
            if (renderFlag.SelectedIndex < 0) renderFlag.SelectedIndex = 0;
            layout.Controls.Add(renderFlag, 1, row);
            row++;
        }

        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        layout.Controls.Add(CreateLabel(
            target.Component.IsProp ? "PROP FLAGS" : "DRAWABLE FLAGS",
            9,
            TextPrimary,
            FontStyle.Bold), 0, row);
        layout.SetColumnSpan(layout.GetControlFromPosition(0, row)!, 2);
        row++;

        var flags = new CheckedListBox
        {
            BackColor = InputBackground,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            CheckOnClick = true,
            MultiColumn = true,
            ColumnWidth = 215,
            Dock = DockStyle.Fill,
            Font = PickMonoFont(8.5F)
        };
        foreach (YmtFlagOption option in ClothingImporter.DrawableFlags)
        {
            flags.Items.Add(option, (currentSettings.Flags & option.Value) != 0);
        }
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 185));
        layout.Controls.Add(flags, 0, row);
        layout.SetColumnSpan(flags, 2);
        row++;

        CheckBox? specialEnabled = null;
        NumericUpDown? specialValue = null;
        if (target.Component.Code is "feet" or "p_head")
        {
            bool isHeel = target.Component.Code == "feet";
            float currentValue = isHeel ? currentSettings.HeelHeight : currentSettings.HairScale;
            specialEnabled = new CheckBox
            {
                Text = isHeel ? "ENABLE HEEL HEIGHT" : "CUT / SCALE HAIR",
                Checked = currentValue != 0,
                ForeColor = TextPrimary,
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat
            };
            specialValue = new NumericUpDown
            {
                DecimalPlaces = 2,
                Increment = isHeel ? 0.1M : 0.05M,
                Minimum = 0,
                Maximum = isHeel ? 3 : 1,
                Value = currentValue == 0
                    ? (isHeel ? 1 : 0.5M)
                    : Math.Clamp((decimal)currentValue, 0, isHeel ? 3 : 1),
                Enabled = specialEnabled.Checked,
                BackColor = InputBackground,
                ForeColor = TextPrimary,
                Dock = DockStyle.Fill
            };
            specialEnabled.CheckedChanged += (_, _) => specialValue.Enabled = specialEnabled.Checked;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.Controls.Add(specialEnabled, 0, row);
            layout.Controls.Add(specialValue, 1, row);
            row++;

            string hintText = isHeel
                ? "Updates the shoe expression and the creature metadata GTA needs for heel height."
                : "1.00 fully hides compatible hair. Hair must be rigged to MH_Hair_Scale; creature metadata is updated automatically.";
            var hint = CreateLabel(hintText, 8, TextMuted);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.Controls.Add(hint, 0, row);
            layout.SetColumnSpan(hint, 2);
            row++;
        }

        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        row++;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        Button save = CreateButton("Save settings...", (_, _) => dialog.DialogResult = DialogResult.OK, true);
        Button cancel = CreateButton("CANCEL", (_, _) => dialog.DialogResult = DialogResult.Cancel);
        save.Width = 120;
        cancel.Width = 120;
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.Controls.Add(buttons, 0, row);
        layout.SetColumnSpan(buttons, 2);
        dialog.Controls.Add(layout);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!ConfirmRepoWrite("Save in-game settings", DescribeTarget(target) +
                "\n\nUpdate addon metadata, not the model or texture files." +
                (target.Component.Code is "feet" or "p_head" ? " Changed heel or hair settings can also update character metadata." : "") +
                RecoveryHint())) return;

        int globalIndex = _catalog.GetGlobalIndex(target, target.Component.DefaultOffset(target.Gender));
        uint knownFlags = ClothingImporter.DrawableFlags.Aggregate(0U, (mask, option) => mask | option.Value);
        uint updatedFlags = currentSettings.Flags & ~knownFlags;
        foreach (YmtFlagOption option in flags.CheckedItems.Cast<YmtFlagOption>()) updatedFlags |= option.Value;
        float updatedHeelHeight = target.Component.Code == "feet" && specialEnabled!.Checked
            ? (float)specialValue!.Value
            : 0;
        float updatedHairScale = target.Component.Code == "p_head" && specialEnabled!.Checked
            ? (float)specialValue!.Value
            : 0;
        var updatedSettings = new YmtSettings(
            (string)audio.SelectedItem!,
            updatedFlags,
            renderFlag?.SelectedItem as string ?? currentSettings.RenderFlag,
            updatedHeelHeight,
            updatedHairScale);
        try
        {
            SetBusy(true, $"UPDATING YMT METADATA FOR {target.Component.Code.ToUpperInvariant()} #{globalIndex}...");
            YmtSettingsUpdateResult result = await Task.Run(() => ClothingImporter.SetYmtSettings(
                _catalog.RootPath,
                target,
                updatedSettings));
            if (!await ReloadAfterWriteAsync(_catalog.RootPath)) return;
            ClothingEntry? refreshed = _catalog.FindByGlobalIndex(
                target.Gender,
                target.Component,
                globalIndex,
                target.Component.DefaultOffset(target.Gender));
            ShowResults(refreshed == null ? [] : [refreshed]);
            SetStatus(
                $"UPDATED {target.Component.Code.ToUpperInvariant()} #{globalIndex}" + BackupStatus(result.BackupDirectory) +
                (result.CreatureMetadataPath == null ? string.Empty : $" / {Path.GetFileName(result.CreatureMetadataPath)}"),
                false);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private bool? ChooseHasSkin(string modelPath)
    {
        string sourceModelName = Path.GetFileNameWithoutExtension(modelPath);
        if (sourceModelName.EndsWith("_r", StringComparison.OrdinalIgnoreCase)) return true;
        if (sourceModelName.EndsWith("_u", StringComparison.OrdinalIgnoreCase)) return false;

        DialogResult choice = MessageBox.Show(
            this,
            "Does this model expose player skin?\n\nYES = _r model (skin/race textures)\nNO = _u model (universal texture)",
            "Model texture type",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);
        return choice == DialogResult.Cancel ? null : choice == DialogResult.Yes;
    }

    private ComponentDefinition? ChooseDuplicateCategory(ClothingEntry source)
    {
        var choices = ClothingComponents.All
            .Where(component => !component.IsProp &&
                !component.Code.Equals(source.Component.Code, StringComparison.OrdinalIgnoreCase))
            .ToList();
        using var dialog = new Form
        {
            Text = "Duplicate into category",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(520, 170),
            BackColor = BackgroundTop,
            ForeColor = TextPrimary,
            Font = Font,
            Padding = new Padding(20)
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(CreateLabel(
            $"COPY {source.Component.Code.ToUpperInvariant()} TO:",
            11,
            TextPrimary,
            FontStyle.Bold), 0, 0);
        ComboBox category = CreateComboBox();
        category.Dock = DockStyle.Fill;
        category.DataSource = choices;
        category.DisplayMember = nameof(ComponentDefinition.Display);
        layout.Controls.Add(category, 0, 1);
        var buttons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        Button duplicate = CreateButton("OK", (_, _) => dialog.DialogResult = DialogResult.OK, true);
        Button cancel = CreateButton("CANCEL", (_, _) => dialog.DialogResult = DialogResult.Cancel);
        buttons.Controls.Add(cancel, 1, 0);
        buttons.Controls.Add(duplicate, 2, 0);
        layout.Controls.Add(buttons, 0, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = duplicate;
        dialog.CancelButton = cancel;

        return dialog.ShowDialog(this) == DialogResult.OK
            ? category.SelectedItem as ComponentDefinition
            : null;
    }

    private async Task LocateNumberAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        if (!EnsureCatalog() || SelectedComponent is not { } component)
        {
            return;
        }

        int index = (int)_clothingNumber.Value;
        Gender gender = SelectedGender;
        int baseOffset = LookupOffset(_catalog!.RootPath, gender, component);
        if (index < baseOffset)
        {
            if (component.IsProp)
            {
                ShowResults(Array.Empty<ClothingEntry>());
                SetStatus("BASE-GAME PROP EXTRACTION IS NOT YET SUPPORTED", true);
                return;
            }

            SetBusy(true, "INDEXING BASE-GAME/DLC CLOTHING WITH CODEWALKER...");
            try
            {
                _baseGameCatalog ??= await BaseGameCatalog.LoadAsync();
                BaseGameClothingEntry? baseMatch = _baseGameCatalog.Find(gender, component, index);
                if (baseMatch == null)
                {
                    ShowResults(Array.Empty<ClothingEntry>());
                    SetStatus($"NO BASE-GAME MODEL FOUND FOR CLOTHING NUMBER {index}", true);
                    return;
                }

                ShowBaseResult(baseMatch);
                SetStatus(
                    $"FOUND ROCKSTAR ITEM / FIVEM BUILD {_baseGameCatalog.Installation.GameBuild} / {_baseGameCatalog.Installation.DlcName}",
                    false);
            }
            catch (Exception exception)
            {
                ShowError(exception.Message);
            }
            finally
            {
                SetBusy(false);
            }
            return;
        }

        ClothingEntry? match = _catalog!.FindByGlobalIndex(gender, component, index, baseOffset, includeMissing: true);
        if (match is null)
        {
            ShowResults(Array.Empty<ClothingEntry>());
            SetStatus($"NO COMPILED FILE FOUND FOR CLOTHING NUMBER {index}", true);
            return;
        }

        ShowResults(new[] { match });
        bool missing = !File.Exists(match.FilePath);
        int repoIndex = _catalog.GetGlobalIndex(match, component.DefaultOffset(gender));
        string number = index == repoIndex ? $"Clothing #{index}" : $"Lookup #{index} maps to repo clothing #{repoIndex}";
        SetStatus(missing ? $"{number}. Metadata exists, but the streamed model is missing." : $"{number} found.", missing);
    }

    private async Task LocateDuplicatesAsync()
    {
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        if (!EnsureCatalog())
        {
            return;
        }

        string filePath = _manualFile.Text.Trim();
        if (!File.Exists(filePath))
        {
            ShowError("Select a compiled .ydd file first.");
            return;
        }

        SetBusy(true, "HASHING SAME-SIZE CANDIDATES...");
        try
        {
            IReadOnlyList<ClothingEntry> matches = await _catalog!.FindDuplicatesAsync(filePath);
            ShowResults(matches);
            SetStatus(matches.Count == 0 ? "NO MATCHES FOUND" : $"{matches.Count} MATCH{(matches.Count == 1 ? string.Empty : "ES")} FOUND", matches.Count == 0);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ShowResults(
        IEnumerable<ClothingEntry> entries,
        IReadOnlyDictionary<string, ClothingModelQuality>? qualityByPath = null)
    {
        _showingQualityResults = false;
        _selectedBaseEntry = null;
        _extractBaseFiles.Enabled = false;
        _replaceDrawable.Enabled = _replaceTexture.Enabled = false;
        _deleteDrawable.Enabled = _blacklistDrawable.Enabled = false;
        _editYmtSettings.Enabled = false;
        _copyResultPath.Enabled = false;
        _openResultPath.Enabled = false;
        _openPreview.Enabled = false;
        _duplicateIntoCategory.Enabled = false;
        _results.Rows.Clear();
        foreach (ClothingEntry entry in entries)
        {
            int baseOffset = _offsets[(entry.Gender, entry.Component.Code)];
            int globalIndex = _catalog!.GetGlobalIndex(entry, baseOffset);
            string slot = entry.Component.IsProp ? $"PROP {entry.Component.Slot}" : entry.Component.Slot.ToString();
            string relativePath = Path.GetRelativePath(_catalog.RootPath, entry.FilePath);
            ClothingModelQuality quality = qualityByPath?.GetValueOrDefault(entry.FilePath)
                ?? (File.Exists(entry.FilePath)
                    ? _catalog.InspectQuality(entry)
                    : new ClothingModelQuality("MISSING YDD", "This slot still has YMT metadata. Delete Item can make it reusable."));
            _gitHistory.TryGetValue(Path.GetFullPath(entry.FilePath), out GitFileChange? git);
            int rowIndex = _results.Rows.Add(
                entry.Gender.ToString().ToUpperInvariant(),
                slot,
                entry.Component.Code.ToUpperInvariant(),
                globalIndex,
                entry.Pack,
                entry.RelativeIndex,
                entry.TextureCount,
                quality.HighPolygons,
                quality.Summary,
                git?.Hash ?? "—",
                relativePath);
            SetQualityCells(_results.Rows[rowIndex], quality);
            _results.Rows[rowIndex].Cells[9].ToolTipText = git?.Tooltip ?? "No committed Git history found for this file.";
            _results.Rows[rowIndex].Cells[10].ToolTipText = entry.FilePath;
            _results.Rows[rowIndex].Tag = entry;
        }

        _showingQualityResults = qualityByPath != null;
        _qualityFilterRow.Height = _showingQualityResults ? 44 : 0;
        _qualityFilters.Visible = _showingQualityResults;
        if (_showingQualityResults)
        {
            ClothingEntry[] results = _results.Rows.Cast<DataGridViewRow>().Select(row => (ClothingEntry)row.Tag!).ToArray();
            _updatingQualityFilters = true;
            PopulateQualityFilter(_qualityGender, "ALL GENDERS", results.Select(entry => entry.Gender).Distinct().Order().Cast<object>());
            PopulateQualityFilter(_qualityComponent, "ALL COMPONENTS", results.Select(entry => entry.Component.Label).Distinct().Order().Cast<object>());
            PopulateQualityFilter(_qualityPack, "ALL ADDONS", results.Select(entry => entry.Pack).Distinct().Order().Cast<object>());
            _updatingQualityFilters = false;
            FilterQualityResults();
        }
        else
        {
            _exportQuality.Enabled = false;
            _resultCount.Text = $"{_results.Rows.Count} RESULT{(_results.Rows.Count == 1 ? string.Empty : "S")}";
        }
        UpdateResultActions();
    }

    private static void SetQualityCells(DataGridViewRow row, ClothingModelQuality quality)
    {
        row.Cells[7].Value = quality.HighPolygons;
        row.Cells[8].Value = quality.Summary;
        row.Cells[8].ToolTipText = quality.Details;
        row.Cells[8].Tag = quality.TextureWarnings;
        row.Cells[8].Style.ForeColor = quality.Summary == "OK"
            ? Color.FromArgb(120, 220, 150)
            : Color.FromArgb(255, 180, 50);
    }

    private void ShowTextureWarnings()
    {
        if (_results.Rows.Count != 1 || _results.Rows[0].Cells[8].Tag is not IReadOnlyList<string> warnings) return;
        string remaining = warnings.Count > 5 ? $"\n\nSee Model QC for all {warnings.Count} warnings." : "";
        MessageBox.Show(this, string.Join("\n\n", warnings.Take(5)) + remaining,
            "Imported item needs texture review", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private static void PopulateQualityFilter(ComboBox filter, string all, IEnumerable<object> options)
    {
        object? selected = filter.SelectedItem;
        filter.Items.Clear();
        filter.Items.Add(all);
        filter.Items.AddRange(options.ToArray());
        filter.SelectedIndex = selected != null && filter.Items.Contains(selected) ? filter.Items.IndexOf(selected) : 0;
    }

    private void ClearQualityFilters()
    {
        _updatingQualityFilters = true;
        _qualityGender.SelectedIndex = _qualityComponent.SelectedIndex = _qualityPack.SelectedIndex = 0;
        _updatingQualityFilters = false;
        FilterQualityResults();
    }

    private bool MatchesQualityFilters(ClothingEntry entry) =>
        (_qualityGender.SelectedItem is not Gender gender || entry.Gender == gender) &&
        (_qualityComponent.SelectedIndex <= 0 || entry.Component.Label == (string)_qualityComponent.SelectedItem!) &&
        (_qualityPack.SelectedItem is not int pack || entry.Pack == pack);

    private void FilterQualityResults()
    {
        if (!_showingQualityResults || _updatingQualityFilters) return;
        if (_results.CurrentRow?.Tag is ClothingEntry current && !MatchesQualityFilters(current))
        {
            _results.CurrentCell = null;
            _results.ClearSelection();
        }
        int visible = 0;
        foreach (DataGridViewRow row in _results.Rows)
        {
            row.Visible = row.Tag is ClothingEntry entry && MatchesQualityFilters(entry);
            if (row.Visible) visible++;
        }
        _resultCount.Text = $"{visible:N0}/{_results.Rows.Count:N0}";
        _exportQuality.Enabled = visible > 0;
        UpdateResultActions();
    }

    private void RefreshResultQuality(ClothingEntry entry, ClothingModelQuality quality)
    {
        DataGridViewRow? FindRow(string? path) => _results.Rows.Cast<DataGridViewRow>().FirstOrDefault(row =>
            row.Tag is ClothingEntry item && item.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase));
        DataGridViewRow? editedRow = FindRow(entry.FilePath);
        if (editedRow == null) return;
        string? selectedPath = SelectedResult()?.FilePath;
        int columnIndex = _results.CurrentCell?.ColumnIndex ?? 0;
        int firstDisplayed = _results.FirstDisplayedScrollingRowIndex;
        int horizontalOffset = _results.HorizontalScrollingOffset;

        editedRow.Tag = entry;
        SetQualityCells(editedRow, quality);
        if (_results.SortedColumn is { } column && _results.SortOrder != SortOrder.None)
        {
            _results.Sort(column, _results.SortOrder == SortOrder.Descending
                ? System.ComponentModel.ListSortDirection.Descending
                : System.ComponentModel.ListSortDirection.Ascending);
        }
        _results.ClearSelection();
        if (FindRow(selectedPath) is { Visible: true } selected)
        {
            _results.CurrentCell = selected.Cells[columnIndex];
            selected.Selected = true;
        }
        if (firstDisplayed >= 0)
        {
            DataGridViewRow[] visibleRows = _results.Rows.Cast<DataGridViewRow>().Where(row => row.Visible).ToArray();
            DataGridViewRow? top = visibleRows.FirstOrDefault(row => row.Index >= firstDisplayed) ?? visibleRows.LastOrDefault();
            if (top != null) _results.FirstDisplayedScrollingRowIndex = top.Index;
        }
        _results.HorizontalScrollingOffset = horizontalOffset;
        if (_showingQualityResults) FilterQualityResults();
        else UpdateResultActions();
    }

    private void ShowBaseResult(BaseGameClothingEntry entry)
    {
        _showingQualityResults = false;
        _qualityFilterRow.Height = 0;
        _qualityFilters.Visible = false;
        _selectedBaseEntry = entry;
        _extractBaseFiles.Enabled = true;
        _replaceDrawable.Enabled = _replaceTexture.Enabled = false;
        _deleteDrawable.Enabled = _blacklistDrawable.Enabled = false;
        _editYmtSettings.Enabled = false;
        _copyResultPath.Enabled = false;
        _openResultPath.Enabled = false;
        _openPreview.Enabled = false;
        _duplicateIntoCategory.Enabled = false;
        _exportQuality.Enabled = false;
        _results.Rows.Clear();
        string slot = entry.Component.IsProp ? $"PROP {entry.Component.Slot}" : entry.Component.Slot.ToString();
        string fileSummary = entry.ModelArchivePath +
            (entry.TextureArchivePaths.Count == 0 ? string.Empty : $"  +  {entry.TextureArchivePaths.Count} YTD");
        int rowIndex = _results.Rows.Add(
            entry.Gender.ToString().ToUpperInvariant(),
            slot,
            entry.Component.Code.ToUpperInvariant(),
            entry.GlobalIndex,
            "R*",
            entry.RelativeIndex,
            entry.TextureArchivePaths.Count,
            null,
            "ROCKSTAR",
            "—",
            fileSummary);
        _results.Rows[rowIndex].Cells[10].ToolTipText = string.Join(
            Environment.NewLine,
            new[] { entry.ModelArchivePath }.Concat(entry.TextureArchivePaths));
        _resultCount.Text = "1 RESULT";
    }

    private void UpdateResultActions()
    {
        bool idle = !_operationActive && !_progress.Active;
        ClothingEntry? entry = idle && IndexedRootIsCurrent() ? SelectedResult() : null;
        _previewItem.Enabled = entry != null && File.Exists(entry.FilePath);
        _extractBaseFiles.Enabled = idle && (_selectedBaseEntry != null && _baseGameCatalog != null ||
            entry != null && File.Exists(entry.FilePath));
        _exportQuality.Enabled = idle && IndexedRootIsCurrent() && _showingQualityResults &&
            _results.Rows.Cast<DataGridViewRow>().Any(row => row.Visible);
        _openPreview.Enabled = entry != null && File.Exists(entry.FilePath);
        _copyResultPath.Enabled = entry != null && File.Exists(entry.FilePath);
        _openResultPath.Enabled = entry != null && File.Exists(entry.FilePath);
        _replaceDrawable.Enabled = entry is { Component.IsProp: false } && File.Exists(entry.FilePath);
        _replaceTexture.Enabled = entry is { TextureCount: > 0 } && File.Exists(entry.FilePath);
        _deleteDrawable.Enabled = entry != null;
        _blacklistDrawable.Enabled = entry != null && File.Exists(entry.FilePath);
        _editYmtSettings.Enabled = entry != null && File.Exists(entry.FilePath);
        _duplicateIntoCategory.Enabled = entry is { Component.IsProp: false } && File.Exists(entry.FilePath);
        _generateLods.Enabled = entry != null &&
            File.Exists(entry.FilePath) &&
            Path.GetExtension(entry.FilePath).Equals(".ydd", StringComparison.OrdinalIgnoreCase);
        UpdatePreviewButton();
    }

    private ClothingEntry? SelectedResult() => _results.SelectedRows.Count == 1
        ? _results.SelectedRows[0].Tag as ClothingEntry
        : null;

    private void CopyResultPath(object? sender, EventArgs e)
    {
        if (SelectedResult() is not { } entry || !File.Exists(entry.FilePath)) return;
        try
        {
            Clipboard.SetText(entry.FilePath);
            SetStatus("COPIED FILE PATH", false);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private void OpenResultPath(object? sender, EventArgs e)
    {
        if (SelectedResult() is not { } entry || !File.Exists(entry.FilePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = true,
                ArgumentList = { "/select,", entry.FilePath }
            });
            SetStatus("OPENED FILE LOCATION", false);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private void AddSelectedToOutfit(object? sender, EventArgs e)
    {
        if (_results.SelectedRows.Count != 1 || _results.SelectedRows[0].Tag is not ClothingEntry entry || !File.Exists(entry.FilePath))
        {
            ShowError("Select a custom clothing model result first.");
            return;
        }

        if (_outfit.Count > 0 && _outfit[0].Gender != entry.Gender)
        {
            ShowError($"The outfit already contains {_outfit[0].Gender.ToString().ToLowerInvariant()} items. Clear it before adding {entry.Gender.ToString().ToLowerInvariant()} clothing.");
            return;
        }

        bool replaced = AddOrReplaceOutfitItem(_outfit, entry);
        RefreshOutfit();
        SetStatus(
            replaced
                ? $"REPLACED {entry.Component.Code.ToUpperInvariant()} IN OUTFIT"
                : $"ADDED {entry.Component.Code.ToUpperInvariant()} TO OUTFIT",
            false);
    }

    private static bool AddOrReplaceOutfitItem(List<ClothingEntry> outfit, ClothingEntry entry)
    {
        int existingIndex = outfit.FindIndex(item =>
            item.Component.Slot == entry.Component.Slot &&
            item.Component.IsProp == entry.Component.IsProp);
        if (existingIndex < 0)
        {
            outfit.Add(entry);
            return false;
        }

        outfit[existingIndex] = entry;
        return true;
    }

    private void RemoveOutfitItem(object? sender, EventArgs e)
    {
        int index = _outfitItems.SelectedIndex;
        if (index < 0 || index >= _outfit.Count)
        {
            return;
        }

        _outfit.RemoveAt(index);
        RefreshOutfit();
        SetStatus("REMOVED ITEM FROM OUTFIT", false);
    }

    private void ClearOutfit(object? sender, EventArgs e)
    {
        _outfit.Clear();
        RefreshOutfit();
        SetStatus("OUTFIT CLEARED", false);
    }

    private void RefreshOutfit()
    {
        _outfitItems.Items.Clear();
        foreach (ClothingEntry entry in _outfit)
        {
            int globalIndex = _catalog?.GetGlobalIndex(entry, _offsets[(entry.Gender, entry.Component.Code)]) ?? entry.RelativeIndex;
            string slot = entry.Component.IsProp ? $"PROP {entry.Component.Slot}" : $"COMP {entry.Component.Slot}";
            _outfitItems.Items.Add($"{slot,-7}  {entry.Component.Code.ToUpperInvariant(),-8}  #{globalIndex,-4}  {Path.GetFileName(entry.FilePath)}");
        }

        UpdatePreviewButton();
        _clearOutfit.Enabled = _outfit.Count > 0;
        _removeOutfitItem.Enabled = false;
    }

    private void PreviewSelectedItem(object? sender, EventArgs e)
    {
        if (!_previewItem.Enabled || SelectedResult() is not { } selected || !File.Exists(selected.FilePath)) return;
        try
        {
            using var dialog = new ClothingPreviewDialog(selected.FilePath, _catalog!.FindTextures(selected));
            dialog.ShowDialog(this);
        }
        catch (Exception exception) { ShowError(exception.Message); }
    }

    private async void PreviewOutfit(object? sender, EventArgs e)
    {
        if (!_previewOutfit.Enabled) return;
        using IDisposable? operation = BeginOperation();
        if (operation == null) return;
        try
        {
            var request = OutfitPreviewRequest.Create(_catalog!, _outfit);
            string requestJson = request.Serialize();
            string[] previewCandidates =
            [
                Path.Combine(AppContext.BaseDirectory, "tools", "grzyClothTool-outfit", "grzyClothTool.exe"),
                Path.Combine(AppContext.BaseDirectory, "..", "tools", "grzyClothTool-outfit", "grzyClothTool.exe"),
            ];
            string? previewExe = previewCandidates.Select(Path.GetFullPath).FirstOrDefault(path => File.Exists(path) &&
                File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "BLRP-outfit-v2.txt")));
            if (previewExe == null)
                throw new FileNotFoundException("The exact-model grzyClothTool helper is missing or outdated. Reinstall the complete BLRP Tools package.");

            SetBusy(true, "Sending outfit to the bundled preview helper...");
            if (await Task.Run(() => TryReusePreview(previewExe, requestJson)))
            {
                SetStatus($"Sent {request.Items.Count} exact outfit model(s) to the open preview helper.", false);
                return;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = previewExe,
                WorkingDirectory = Path.GetDirectoryName(previewExe)!,
                UseShellExecute = true
            };
            string requestDirectory = Path.Combine(Path.GetTempPath(), "BLRP-Outfit-Requests");
            Directory.CreateDirectory(requestDirectory);
            string requestFile = Path.Combine(requestDirectory, $"{Guid.NewGuid():N}.json");
            startInfo.ArgumentList.Add("--blrp-outfit-file");
            startInfo.ArgumentList.Add(requestFile);
            try
            {
                using (var stream = new FileStream(requestFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.Write(requestJson);
                using Process? child = Process.Start(startInfo);
                if (child == null) throw new InvalidOperationException("The bundled preview helper did not start.");
            }
            catch
            {
                try { File.Delete(requestFile); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                throw;
            }
            SetStatus($"Started the preview helper with {request.Items.Count} exact model(s). Complete its GTA setup if prompted.", false);
        }
        catch (Exception exception) { ShowError(exception.Message); }
        finally { SetBusy(false); }
    }

    private void UpdatePreviewButton()
    {
        _previewOutfit.Text = $"Preview outfit ({_outfit.Count})";
        _previewOutfit.Enabled = !_operationActive && !_progress.Active && IndexedRootIsCurrent() &&
            _outfit.Count > 0;
    }

    private static bool TryReusePreview(string previewExe, string requestJson)
    {
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(previewExe)))
        {
            using (process)
            {
                try
                {
                    if (!string.Equals(process.MainModule?.FileName, previewExe, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    using var pipe = new NamedPipeClientStream(
                        ".",
                        $"BLRP-grzyClothTool-outfit-{process.Id}-v2",
                        PipeDirection.Out);
                    pipe.Connect(500);
                    using var writer = new BinaryWriter(pipe, Encoding.UTF8, leaveOpen: true);
                    writer.Write(requestJson);
                    writer.Flush();
                    return true;
                }
                catch
                {
                    // An older or still-starting helper has no outfit pipe; launch the updated helper below.
                }
            }
        }

        return false;
    }

    private async void ExtractBaseFiles(object? sender, EventArgs e)
    {
        if (!_extractBaseFiles.Enabled) return;
        ClothingCatalog? catalog = _catalog;
        ClothingEntry? custom = IndexedRootIsCurrent() ? SelectedResult() : null;
        BaseGameCatalog? baseCatalog = _baseGameCatalog;
        BaseGameClothingEntry? rockstar = _selectedBaseEntry;
        bool isRockstar = rockstar != null && baseCatalog != null;
        if (!isRockstar && (custom == null || catalog == null || !File.Exists(custom.FilePath))) return;
        using IDisposable? operation = BeginOperation(needsRepo: !isRockstar);
        if (operation == null) return;

        string model = isRockstar ? rockstar!.ModelName : Path.GetFileNameWithoutExtension(custom!.FilePath);
        string safeName = string.Concat(model.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        string defaultRoot = @"D:\BLRP-Clothing-Exports";
        using var dialog = new SaveFileDialog
        {
            Title = "Export selected item to a ZIP",
            Filter = "ZIP archive (*.zip)|*.zip",
            FileName = safeName + ".zip",
            InitialDirectory = Directory.Exists(defaultRoot) ? defaultRoot : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            AddExtension = true,
            DefaultExt = "zip",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string destination = dialog.FileName;
        bool overwrite = File.Exists(destination);
        if (overwrite && MessageBox.Show(this, $"Replace this existing ZIP?\n\n{destination}", "Replace export ZIP",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;

        SetBusy(true, "Packaging the selected model and textures...");
        try
        {
            int textures = await Task.Run(() => isRockstar
                ? SelectedItemExport.Rockstar(baseCatalog!, rockstar!, destination, overwrite)
                : SelectedItemExport.Custom(catalog!, custom!, destination, overwrite));
            string outcome = textures == 0
                ? "Exported the model. No separate texture files were found."
                : $"Exported one model and {textures} texture file{(textures == 1 ? string.Empty : "s")}.";
            SetStatus($"{outcome} {destination}", false);
            MessageBox.Show(this, outcome + (isRockstar
                    ? " The GTA archives were not changed."
                    : " Keep the included manifest to reimport the same files from Blacklist bundles.") +
                $"\n\n{destination}", "Item exported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception exception)
        {
            ShowError($"Could not export the selected item. The source files were not changed.\n\n{exception.Message}");
        }
        finally { SetBusy(false); }
    }

    private int? NumberingOverride(string root, Gender gender, ComponentDefinition component) =>
        _lookupOffsets.TryGetValue((root.ToUpperInvariant(), gender, component.Code), out int value) ? value : null;

    private int LookupOffset(string root, Gender gender, ComponentDefinition component) =>
        NumberingOverride(root, gender, component) ?? component.DefaultOffset(gender);

    private void SetNumberingOverride(string root, Gender gender, ComponentDefinition component, int? value)
    {
        var key = (root.ToUpperInvariant(), gender, component.Code);
        if (value is int number)
        {
            if (number < _clothingNumber.Minimum || number > _clothingNumber.Maximum)
                throw new ArgumentOutOfRangeException(nameof(value));
            _lookupOffsets[key] = number;
        }
        else _lookupOffsets.Remove(key);
    }

    private void EditNumbering(object? sender, EventArgs e)
    {
        if (_operationActive || _progress.Active || SelectedComponent is not { } component) return;
        string? root = CanonicalRoot(_rootPath.Text);
        if (root == null || !Directory.Exists(root))
        {
            ShowError("Choose an existing EUP folder first. The override applies only to that folder, gender and component.");
            return;
        }

        Gender gender = SelectedGender;
        int automatic = component.DefaultOffset(gender);
        int? current = NumberingOverride(root, gender, component);
        using var dialog = new Form
        {
            Text = "Advanced numbering",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(565, 320),
            BackColor = BackgroundTop,
            ForeColor = TextPrimary,
            Font = PickMonoFont(10F),
            Padding = new Padding(22)
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        foreach (int height in new[] { 38, 35, 34, 40, 64, 43 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));

        layout.Controls.Add(CreateLabel($"{gender} / {component.Display}", 14, TextPrimary, FontStyle.Bold), 0, 0);
        var path = CreateLabel(root, 9, TextMuted);
        path.AutoEllipsis = true;
        path.AccessibleDescription = root;
        layout.Controls.Add(path, 0, 1);
        var automaticChoice = new RadioButton
        {
            Text = $"Automatic (first custom item #{automatic})", Checked = current == null, Dock = DockStyle.Fill
        };
        layout.Controls.Add(automaticChoice, 0, 2);
        var customRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var customChoice = new RadioButton { Text = "Override first custom item #", Checked = current != null, Width = 280 };
        NumericUpDown number = CreateNumberInput((int)_clothingNumber.Minimum, (int)_clothingNumber.Maximum);
        number.Width = 122;
        number.Value = current ?? automatic;
        number.Enabled = customChoice.Checked;
        customChoice.CheckedChanged += (_, _) => { if (customChoice.Checked) automaticChoice.Checked = false; number.Enabled = customChoice.Checked; };
        automaticChoice.CheckedChanged += (_, _) => { if (automaticChoice.Checked) customChoice.Checked = false; };
        number.AccessibleName = "First custom item number override";
        customRow.Controls.Add(customChoice);
        customRow.Controls.Add(number);
        layout.Controls.Add(customRow, 0, 3);
        layout.Controls.Add(CreateLabel(
            "Only changes Find by number for this folder and category, until you close the app. Results still show repo numbers. This does not renumber files, imports, or access rules.",
            9, TextMuted), 0, 4);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var apply = CreateButton("Apply lookup setting", (_, _) => dialog.DialogResult = DialogResult.OK, true);
        var cancel = CreateButton("Cancel", (_, _) => dialog.DialogResult = DialogResult.Cancel);
        apply.Width = 196;
        cancel.Width = 105;
        actions.Controls.Add(apply);
        actions.Controls.Add(cancel);
        layout.Controls.Add(actions, 0, 5);
        dialog.Controls.Add(layout);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        int? chosen = customChoice.Checked ? decimal.ToInt32(number.Value) : null;
        if (current == chosen) return;
        SetNumberingOverride(root, gender, component, chosen);
        SelectionChanged();
        ShowResults([]);
        SetStatus(chosen is int value
            ? $"Find by number now starts custom items at #{value} for {gender} {component.Label}. Repository numbers are unchanged."
            : $"Automatic numbering restored for {gender} {component.Label}. First custom lookup: #{automatic}.", false);
    }

    private void SelectionChanged()
    {
        if (SelectedComponent is not { } component) return;
        string? root = CanonicalRoot(_rootPath.Text);
        int? custom = root == null ? null : NumberingOverride(root, SelectedGender, component);
        _customStart.ReadOnly = true;
        _customStart.Text = (custom ?? component.DefaultOffset(SelectedGender)).ToString();
        _firstCustomHint.Text = $"First custom item: #{_customStart.Text} / {(custom.HasValue ? "lookup override" : "automatic")}";
    }

    private void BrowseRoot(object? sender, EventArgs e)
    {
        if (_operationActive || _progress.Active) return;
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select the BadlandsRP_EUP directory",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_rootPath.Text) ? _rootPath.Text : @"D:\"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            AcceptWorkspaceFolder(dialog.SelectedPath);
        }
    }

    private void AcceptWorkspaceFolder(string path)
    {
        string? selected = CanonicalRoot(path);
        if (selected == null || !Directory.Exists(selected)) return;
        _rootPath.Text = selected;
        ImportDirectories.RememberWorkspace(selected);
    }

    internal static bool WorkspaceSelfTest(string folder, bool choose)
    {
        using var form = new MainForm(initialiseWorkspace: false);
        if (choose) form.AcceptWorkspaceFolder(folder);
        return string.Equals(CanonicalRoot(form._rootPath.Text), CanonicalRoot(folder), StringComparison.OrdinalIgnoreCase);
    }

    private void BrowseYdd(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select compiled clothing model",
            Filter = "Compiled clothing (*.ydd)|*.ydd",
            CheckFileExists = true,
            InitialDirectory = Directory.Exists(_rootPath.Text) ? _rootPath.Text : @"D:\"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _manualFile.Text = dialog.FileName;
        }
    }

    private bool EnsureCatalog()
    {
        if (IndexedRootIsCurrent()) return true;

        ShowError("Scan the displayed EUP folder before using this action.");
        return false;
    }

    private void SetBusy(bool busy, string? text = null)
    {
        _progress.Active = busy;
        UpdateRepoActions();
        if (text != null)
        {
            SetStatus(text, false);
        }
    }

    internal static bool SelfTest()
    {
        using var form = new MainForm();
        form.PopulateBusinesses(["Angels of Death", "LEO", "LSFD"]);
        form._business.SelectedItem = "LEO";
        form._businessSearch.Text = "of de";
        bool blacklistSearchWorks = form.SelectedBusiness == "LEO" && form._business.Items.Contains("Angels of Death") && !form._business.Items.Contains("LSFD");
        form._businessSearch.Clear();
        form.SetBusy(true);
        form.SetBusy(false);
        var outfit = new List<ClothingEntry>();
        ComponentDefinition top = ClothingComponents.ByCode["jbib"];
        ComponentDefinition shoes = ClothingComponents.ByCode["feet"];
        const string fixtureRoot = @"C:\fixture";
        int autoTop = top.DefaultOffset(Gender.Male);
        form.SetNumberingOverride(fixtureRoot, Gender.Male, top, autoTop + 17);
        bool numberingIsScoped = form.LookupOffset(fixtureRoot, Gender.Male, top) == autoTop + 17 &&
            form.LookupOffset(fixtureRoot, Gender.Male, shoes) == shoes.DefaultOffset(Gender.Male) &&
            form.LookupOffset(fixtureRoot, Gender.Female, top) == top.DefaultOffset(Gender.Female) &&
            form.LookupOffset(fixtureRoot + "-other", Gender.Male, top) == autoTop &&
            form._offsets[(Gender.Male, top.Code)] == autoTop;
        form.SetNumberingOverride(fixtureRoot, Gender.Male, top, null);
        numberingIsScoped &= form.LookupOffset(fixtureRoot, Gender.Male, top) == autoTop;
        var firstTop = new ClothingEntry("first.ydd", 1, Gender.Male, top, 1, 0);
        var replacementTop = new ClothingEntry("replacement.ydd", 1, Gender.Male, top, 1, 1);
        AddOrReplaceOutfitItem(outfit, firstTop);
        bool replaced = AddOrReplaceOutfitItem(outfit, replacementTop);
        AddOrReplaceOutfitItem(outfit, new ClothingEntry("shoes.ydd", 1, Gender.Male, shoes, 1, 0));
        form._results.Rows.Add("", "", "", 0, 0, 0, 0, 96L, "", "", "");
        form._results.Rows.Add("", "", "", 0, 0, 0, 0, 956L, "", "", "");
        form._results.Sort(form._results.Columns[7], System.ComponentModel.ListSortDirection.Descending);
        bool polygonSortsNumerically = (long)form._results.Rows[0].Cells[7].Value == 956L;
        return numberingIsScoped && blacklistSearchWorks && form._customStart.ReadOnly &&
               form._customStart.Text == "178" &&
               form._duplicateIntoCategory.Text == "Copy to another slot…" &&
               form._openPreview.Text == "Add to outfit" &&
               form._copyResultPath.Text == "Copy full path" &&
               form._openResultPath.Text == "Open folder" &&
               form._scanQuality.Text == "Audit repo" &&
               form._exportQuality.Text == "Export visible rows…" &&
               form._generateLods.Text == "Review model LODs…" &&
               form._blacklistExport.Text == "Open blacklist bundles…" &&
               form._results.Columns[7].ValueType == typeof(long) &&
               polygonSortsNumerically &&
               form.QualityResultsSelfTest() &&
               !form.IndexedRootIsCurrent() &&
               CsvCell("a,\"b") == "\"a,\"\"b\"" &&
               replaced &&
               outfit.Count == 2 &&
               outfit[0] == replacementTop &&
               form.Cursor != Cursors.WaitCursor &&
               !form._progress.Active;
    }

    private bool QualityResultsSelfTest()
    {
        string root = Path.Combine(Path.GetTempPath(), $"blrp-qc-results-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string firstStream = Path.Combine(root, "clothing_addon_1", "stream");
            string secondStream = Path.Combine(root, "clothing_addon_2", "stream");
            Directory.CreateDirectory(firstStream);
            Directory.CreateDirectory(secondStream);
            for (int index = 0; index < 24; index++)
                File.WriteAllBytes(Path.Combine(secondStream, $"mp_f_freemode_01_mp_f_c_addons_ii^hair_{index:000}_u.ydd"), [1]);
            File.WriteAllBytes(Path.Combine(secondStream, "mp_m_freemode_01_mp_m_c_addons_ii^hair_000_u.ydd"), [1]);
            File.WriteAllBytes(Path.Combine(secondStream, "mp_f_freemode_01_mp_f_c_addons_ii^jbib_000_u.ydd"), [1]);
            File.WriteAllBytes(Path.Combine(firstStream, "mp_f_freemode_01_mp_f_c_addons_i^hair_000_u.ydd"), [1]);
            string backup = Path.Combine(root, ".clothing-locator-backups", "lod-generation");
            Directory.CreateDirectory(backup);
            File.WriteAllBytes(Path.Combine(backup, "mp_f_freemode_01_mp_f_c_addons_ii^hair_000_u.ydd"), [2]);
            ClothingCatalog catalog = ClothingCatalog.LoadAsync(root).GetAwaiter().GetResult();
            _rootPath.Text = root;
            _catalog = catalog;
            UpdateRepoActions();
            var qualities = catalog.Entries.Select((entry, index) => (entry.FilePath,
                Quality: new ClothingModelQuality("NO MED / NO LOW", "Missing LODs", 30_000L + index)))
                .ToDictionary(item => item.FilePath, item => item.Quality, StringComparer.OrdinalIgnoreCase);
            ShowResults(catalog.Entries, qualities);
            _ = _results.Handle;
            PerformLayout();

            _results.CurrentCell = _results.Rows.Cast<DataGridViewRow>()
                .First(row => ((ClothingEntry)row.Tag!).Gender == Gender.Male).Cells[0];
            _qualityGender.SelectedItem = Gender.Female;
            _qualityComponent.SelectedItem = "HAIR";
            _qualityPack.SelectedItem = 2;
            DataGridViewRow[] visible = _results.Rows.Cast<DataGridViewRow>().Where(row => row.Visible).ToArray();
            bool combinedFiltersWork = visible.Length == 24 && _results.Rows.Count == 27 &&
                visible.All(row => row.Tag is ClothingEntry { Gender: Gender.Female, Component.Code: "hair", Pack: 2 }) &&
                SelectedResult()?.Gender != Gender.Male && _resultCount.Text == "24/27";
            _results.Sort(_results.Columns[7], System.ComponentModel.ListSortDirection.Descending);
            visible = _results.Rows.Cast<DataGridViewRow>().Where(row => row.Visible).ToArray();
            ClothingEntry edited = (ClothingEntry)visible[6].Tag!;
            string topPath = ((ClothingEntry)visible[3].Tag!).FilePath;
            _results.CurrentCell = visible[6].Cells[7];
            _results.FirstDisplayedScrollingRowIndex = visible[3].Index;
            _results.HorizontalScrollingOffset = 40;
            int horizontalOffset = _results.HorizontalScrollingOffset;
            Task.Run(() => catalog.FindDuplicatesAsync(edited.FilePath)).GetAwaiter().GetResult();
            File.WriteAllBytes(edited.FilePath, [2]);
            catalog.RefreshModel(edited.FilePath);
            bool hashRefreshWorks = Task.Run(() => catalog.FindDuplicatesAsync(edited.FilePath)).GetAwaiter().GetResult().Count == 1;
            File.WriteAllBytes(edited.FilePath, [2, 3]);
            ClothingEntry refreshed = catalog.RefreshModel(edited.FilePath);
            bool catalogRefreshWorks = refreshed.Length == 2 && catalog.FileCount == 27 &&
                Task.Run(() => catalog.FindDuplicatesAsync(edited.FilePath)).GetAwaiter().GetResult().Count == 1;
            RefreshResultQuality(refreshed, new ClothingModelQuality("OK", "Resolved LOD warnings", 4_000, 2_000, 800));
            DataGridViewRow fixedRow = _results.Rows.Cast<DataGridViewRow>().Single(row => row.Tag is ClothingEntry item && item == refreshed);
            bool refreshPreservesResults = _showingQualityResults && _qualityFilterRow.Height == 44 &&
                _results.Rows.Count == 27 && _results.Rows.Cast<DataGridViewRow>().Count(row => row.Visible) == 24 &&
                _qualityGender.SelectedItem is Gender.Female && (string)_qualityComponent.SelectedItem! == "HAIR" &&
                _qualityPack.SelectedItem is 2 && SelectedResult() == refreshed &&
                _results.CurrentCell?.ColumnIndex == 7 && _results.SortedColumn == _results.Columns[7] &&
                _results.SortOrder == SortOrder.Descending && _exportQuality.Enabled &&
                ((ClothingEntry)_results.Rows[_results.FirstDisplayedScrollingRowIndex].Tag!).FilePath == topPath &&
                _results.HorizontalScrollingOffset == horizontalOffset &&
                (long)fixedRow.Cells[7].Value == 4_000 && (string)fixedRow.Cells[8].Value == "OK" &&
                fixedRow.Cells[8].ToolTipText == "Resolved LOD warnings" && fixedRow.Visible &&
                _results.Rows.Cast<DataGridViewRow>().Where(row => row.Visible).Last() == fixedRow &&
                _results.Rows.Cast<DataGridViewRow>().Count(row => (string)row.Cells[8].Value == "NO MED / NO LOW") == 26;
            DataGridViewRow firstVisible = _results.Rows.Cast<DataGridViewRow>().First(row => row.Visible);
            ClothingEntry firstEntry = (ClothingEntry)firstVisible.Tag!;
            _results.CurrentCell = firstVisible.Cells[7];
            _results.FirstDisplayedScrollingRowIndex = firstVisible.Index;
            int firstVisibleIndex = firstVisible.Index;
            RefreshResultQuality(firstEntry, new ClothingModelQuality("OK", "First row resolved", 3_000, 1_500, 600));
            bool firstRowKeepsScrollPosition = _results.FirstDisplayedScrollingRowIndex == firstVisibleIndex &&
                SelectedResult() == firstEntry && _results.Rows.Count == 27;
            _qualityGender.SelectedItem = Gender.Male;
            _qualityComponent.SelectedItem = "TOPS (JBIB)";
            bool emptyFilterWorks = _resultCount.Text == "0/27" && !_exportQuality.Enabled &&
                SelectedResult() == null && !_generateLods.Enabled;
            ClearQualityFilters();
            bool clearWorks = _resultCount.Text == "27/27" && _exportQuality.Enabled && fixedRow.Visible &&
                _results.Rows.Cast<DataGridViewRow>().All(row => row.Visible);
            ShowResults([refreshed]);
            bool normalResultsWork = !_showingQualityResults && _qualityFilterRow.Height == 0 &&
                _results.Rows.Count == 1 && _results.Rows[0].Visible && !_exportQuality.Enabled;
            _rootPath.Text = Path.Combine(root, "other-repo");
            bool rootInvalidates = _catalog == null && _outfit.Count == 0 && _results.Rows.Count == 0 &&
                !_previewItem.Enabled && !_replaceDrawable.Enabled && !_deleteDrawable.Enabled &&
                _repoActions.All(action => !action.Enabled);
            return rootInvalidates && combinedFiltersWork && hashRefreshWorks && catalogRefreshWorks && refreshPreservesResults && firstRowKeepsScrollPosition &&
                emptyFilterWorks && clearWorks && normalResultsWork;
        }
        finally { Directory.Delete(root, true); }
    }

    private void SetStatus(string text, bool warning)
    {
        _status.Text = text;
        _status.AccessibleDescription = text;
        _status.ForeColor = warning ? Color.FromArgb(255, 180, 50) : AccentLight;
    }

    private void ShowError(string message)
    {
        SetStatus(message.ToUpperInvariant(), true);
        MessageBox.Show(this, message, "BLRP Clothing Utility", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private static async Task<string?> TryBlacklistAsync(Action update)
    {
        try
        {
            await Task.Run(update);
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private string DescribeTarget(ClothingEntry entry)
    {
        int number = _catalog!.GetGlobalIndex(entry, entry.Component.DefaultOffset(entry.Gender));
        return $"{entry.Gender} {entry.Component.Label} #{number} / Addon {entry.Pack}\n{_catalog.RootPath}";
    }

    private bool ConfirmRepoWrite(string title, string scope) =>
        MessageBox.Show(this, scope, title, MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK;

    private static string RecoveryHint() => ImportDirectories.KeepLocalBackups
        ? "\n\nThe original changed files are kept in .clothing-locator-backups. There is no in-app Undo."
        : "\n\nLocal recovery copies are off. There is no in-app Undo.";

    private static string BackupStatus(string? path) =>
        path == null ? string.Empty : $" / Recovery copy: {path}";

    private static string BlacklistStatus(string? business, string? error) => business == null
        ? string.Empty
        : error == null ? $" / BLACKLISTED TO {business}" : " / BLACKLIST FAILED";

    private void ShowBlacklistWarning(string? error)
    {
        if (error == null)
        {
            return;
        }

        MessageBox.Show(
            this,
            "The clothing files were saved, but their access rules were not updated. Fix the access rule before publishing. Do not import the item again.\n\n" + error,
            "BLRP Clothing Utility",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }

    private void ShowTextureImportSummary(
        IReadOnlyList<ClothingTextureImportResult> results,
        IReadOnlyList<TextureBlacklistAssignment> assignments,
        IReadOnlyList<string?> errors,
        string? drawableRestriction,
        string? partialFailure)
    {
        var lines = new List<string>(results.Count + 6)
        {
            partialFailure == null ? "Texture import complete:" : partialFailure,
            string.Empty
        };
        for (int index = 0; index < results.Count; index++)
        {
            int textureIndex = results[index].TextureCount - 1;
            string assignment = drawableRestriction != null
                ? $"DRAWABLE RESTRICTION: {drawableRestriction}"
                : assignments[index].Business ?? "PUBLIC";
            if (errors[index] != null)
            {
                assignment = $"BLACKLIST FAILED ({assignments[index].Business}): {errors[index]}";
            }
            lines.Add($"#{textureIndex}  {Path.GetFileName(assignments[index].TexturePath)}  —  {results[index].Compression}  —  {assignment}");
        }

        if (partialFailure != null)
        {
            lines.Add(string.Empty);
            lines.Add("Not imported (retry only these files):");
            lines.AddRange(assignments.Skip(results.Count).Select(item => Path.GetFileName(item.TexturePath)));
        }
        if (errors.Any(error => error != null))
            lines.Add("\nThese variants are already on disk. Fix their access rules before publishing; do not import them again.");

        MessageBox.Show(
            this,
            string.Join(Environment.NewLine, lines),
            "BLRP Clothing Utility",
            MessageBoxButtons.OK,
            partialFailure != null || errors.Any(error => error != null) ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private Gender SelectedGender => _gender.SelectedItem is Gender gender ? gender : Gender.Male;
    private ComponentDefinition? SelectedComponent => _component.SelectedItem as ComponentDefinition;
    private string? SelectedBusiness => _business.SelectedIndex > 0 ? _business.SelectedItem as string : null;

    private static TextBox CreateTextBox()
    {
        return new TextBox
        {
            BackColor = InputBackground,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 12F),
            AutoSize = false,
            MinimumSize = new Size(0, 35),
            Margin = new Padding(0, 3, 8, 3)
        };
    }

    private static ComboBox CreateComboBox()
    {
        var combo = new ComboBox
        {
            BackColor = InputBackground,
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = new Font("Segoe UI", 12F),
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 29,
            Margin = new Padding(0, 3, 8, 3)
        };
        combo.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index >= 0)
            {
                Rectangle bounds = Rectangle.Inflate(e.Bounds, -5, 0);
                TextRenderer.DrawText(e.Graphics, combo.GetItemText(combo.Items[e.Index]), combo.Font,
                    bounds, e.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            e.DrawFocusRectangle();
        };
        return combo;
    }

    private static NumericUpDown CreateNumberInput(int minimum, int maximum)
    {
        return new NumericUpDown
        {
            Minimum = minimum,
            Maximum = maximum,
            BackColor = InputBackground,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 12F, FontStyle.Bold),
            AutoSize = false,
            MinimumSize = new Size(0, 35),
            TextAlign = HorizontalAlignment.Center,
            Margin = new Padding(0, 3, 8, 3)
        };
    }

    private static Label CreateLabel(string text, float size, Color color, FontStyle style = FontStyle.Regular)
    {
        return new Label
        {
            Text = text,
            ForeColor = color,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", size, style),
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    private static Button CreateButton(string text, EventHandler click, bool primary = false)
    {
        var button = new WorkspaceButton
        {
            Text = text,
            BackColor = primary ? Color.FromArgb(39, 82, 151) : InputBackground,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Dock = DockStyle.Fill,
            Margin = new Padding(5, 2, 0, 2),
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = primary ? AccentLight : Color.FromArgb(90, 100, 149, 237);
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(49, 97, 177) : Color.FromArgb(55, 55, 100);
        button.Click += click;
        return button;
    }
    private sealed class WorkspaceButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled)
            {
                base.OnPaint(e);
                return;
            }

            e.Graphics.Clear(Color.FromArgb(30, 33, 57));
            Rectangle border = Rectangle.Inflate(ClientRectangle, -1, -1);
            if (border.Width <= 0 || border.Height <= 0) return;
            using var pen = new Pen(Color.FromArgb(76, 90, 131));
            e.Graphics.DrawRectangle(pen, border);
            Rectangle textBounds = Rectangle.Inflate(border, -5, -2);
            TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, Color.FromArgb(187, 199, 223),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }
    private static Font PickMonoFont(float size, FontStyle style = FontStyle.Regular)
    {
        return new Font("Cascadia Mono", size, style, GraphicsUnit.Point);
    }
}

internal sealed class BlrpCard : Panel
{
    private readonly Color _top;
    private readonly Color _bottom;
    private readonly Color _border;

    public BlrpCard(Color top, Color bottom, Color border)
    {
        _top = top;
        _bottom = bottom;
        _border = border;
        BackColor = Color.Transparent;
        DoubleBuffered = true;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle bounds = new(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
        using GraphicsPath path = RoundedRectangle(bounds, 12);
        using var brush = new LinearGradientBrush(bounds, _top, _bottom, 135F);
        using var pen = new Pen(Color.FromArgb(155, _border), 2F);
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(pen, path);
    }

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class BlrpProgress : Control
{
    private readonly System.Windows.Forms.Timer _timer;
    private int _position;
    private bool _active;

    public BlrpProgress()
    {
        DoubleBuffered = true;
        _timer = new System.Windows.Forms.Timer { Interval = 35 };
        _timer.Tick += (_, _) =>
        {
            _position = (_position + 12) % Math.Max(1, Width + 80);
            Invalidate();
        };
    }

    public bool Active
    {
        get => _active;
        set
        {
            _active = value;
            if (value) _timer.Start(); else _timer.Stop();
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var background = new SolidBrush(Color.FromArgb(80, 60, 60, 100));
        using var fill = new LinearGradientBrush(ClientRectangle, Color.FromArgb(100, 149, 237), Color.FromArgb(135, 206, 235), 0F);
        e.Graphics.FillRectangle(background, ClientRectangle);
        if (_active)
        {
            e.Graphics.FillRectangle(fill, new Rectangle(_position - 80, 0, 80, Height));
        }
    }
}
