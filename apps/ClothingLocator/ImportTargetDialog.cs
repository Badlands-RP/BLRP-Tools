namespace BLRP.ClothingLocator;

internal sealed class ImportTargetDialog : Form
{
    private readonly ListBox _targets = new();
    private readonly Label _details = new();
    private readonly Button _import = ActionButton("Import item", true);
    private readonly IReadOnlyList<ClothingImportPlan> _plans;

    public ImportTargetDialog(IReadOnlyList<ClothingImportPlan> plans)
    {
        _plans = plans;
        Text = "Review new clothing item";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = new Size(820, 420);
        BackColor = Color.FromArgb(19, 24, 34);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        Padding = new Padding(20);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

        var plan = plans[0];
        layout.Controls.Add(Note("Choose the new item’s slot", 15F, Color.White, FontStyle.Bold), 0, 0);
        layout.Controls.Add(Note($"{plan.Gender} · {plan.Component.Display} · {plan.TexturePaths.Count} texture(s)" +
            Environment.NewLine + "Choosing a slot doesn't change any files.", 10F, Color.LightSkyBlue, FontStyle.Regular), 0, 1);
        _targets.Dock = DockStyle.Fill;
        _targets.BackColor = Color.FromArgb(33, 42, 55);
        _targets.ForeColor = Color.White;
        _targets.BorderStyle = BorderStyle.FixedSingle;
        _targets.IntegralHeight = false;
        _targets.AccessibleName = "Available in-game clothing slots";
        foreach (ClothingImportPlan row in plans)
            _targets.Items.Add($"In-game #{row.GlobalIndex}   ·   Add-on {row.Pack}   ·   " +
                $"{(row.ReusesSlot ? "Reuse empty slot" : "Use next slot")} {row.PackDrawableIndex:000}   ·   " +
                $"{row.RemainingSlots} slots left after import");
        _targets.SelectedIndexChanged += (_, _) => UpdateDetails();
        layout.Controls.Add(_targets, 0, 2);
        _details.Dock = DockStyle.Fill;
        _details.TextAlign = ContentAlignment.MiddleLeft;
        layout.Controls.Add(_details, 0, 3);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var cancel = ActionButton("Cancel", false);
        _import.Click += (_, _) => Confirm();
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(_import);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 0, 4);
        Controls.Add(layout);
        CancelButton = cancel;
        Shown += (_, _) => cancel.Focus();
        _targets.SelectedIndex = 0;
    }

    public ClothingImportPlan? SelectedPlan { get; private set; }

    private void UpdateDetails()
    {
        if (_targets.SelectedIndex < 0) return;
        ClothingImportPlan plan = _plans[_targets.SelectedIndex];
        _details.Text = $"Writes model, textures and game settings in {plan.RootPath}" + Environment.NewLine +
            $"Add-on {plan.Pack} · #{plan.GlobalIndex} · {plan.CountAfterImport}/{plan.SlotLimit} slots used" +
            (plan.NearCapacity ? " · Near capacity" : "") +
            (plan.ReusesSlot ? Environment.NewLine + "Existing access rules on this number may still apply." : "") +
            (plan.UsesExpandedSlot ? Environment.NewLine + "This slot requires updated FiveM clients and server." : "");
        _details.ForeColor = plan.NearCapacity || plan.UsesExpandedSlot ? Color.FromArgb(255, 192, 92) : Color.FromArgb(200, 213, 231);
        _import.Text = $"Import item #{plan.GlobalIndex}";
    }

    private void Confirm()
    {
        if (_targets.SelectedIndex < 0) return;
        SelectedPlan = _plans[_targets.SelectedIndex];
        DialogResult = DialogResult.OK;
    }

    private static Label Note(string text, float size, Color color, FontStyle style) => new()
    {
        Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = color,
        Font = new Font("Segoe UI", size, style)
    };

    private static Button ActionButton(string text, bool primary) => new()
    {
        Text = text, Width = 170, Height = 34,
        BackColor = primary ? Color.FromArgb(24, 85, 165) : Color.FromArgb(47, 58, 73),
        ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold)
    };
}
