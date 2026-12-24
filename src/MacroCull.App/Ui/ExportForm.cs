namespace MacroCull.App.Ui;

/// <summary>Asks where to copy the keepers and what to bring along.</summary>
internal sealed class ExportForm : Form
{
    private readonly TextBox _folder = new() { Width = 380 };
    private readonly CheckBox _raw = new() { Text = "Raw files (CR3)", AutoSize = true };
    private readonly CheckBox _jpeg = new() { Text = "JPEG files", AutoSize = true };
    private readonly CheckBox _sidecars = new() { Text = "XMP sidecars (ratings and labels)", AutoSize = true };
    private readonly CheckBox _stacks = new() { Text = "Put each focus stack in its own folder", AutoSize = true };

    public ExportForm(AppSettings settings, int keeperCount)
    {
        Text = "Copy keepers";
        Icon = AppInfo.LoadIcon();
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        _folder.Text = settings.ExportFolder ?? string.Empty;
        _raw.Checked = settings.ExportRaw;
        _jpeg.Checked = settings.ExportJpeg;
        _sidecars.Checked = settings.ExportSidecars;
        _stacks.Checked = settings.ExportStackSubfolders;

        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "Copy keepers to", UseDescriptionForTitle = true, SelectedPath = _folder.Text };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _folder.Text = dialog.SelectedPath;
            }
        };

        var ok = new Button { Text = "Copy", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_folder.Text) || !(_raw.Checked || _jpeg.Checked))
            {
                MessageBox.Show(this, "Choose a folder, and raw files, JPEG files or both.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.None;
            }
        };

        var layout = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label
        {
            Text = $"{keeperCount} kept frame{(keeperCount == 1 ? string.Empty : "s")} will be copied. Your originals stay where they are, and nothing at the destination is overwritten.",
            AutoSize = true,
            MaximumSize = new Size(480, 0),
            Margin = new Padding(3, 3, 3, 10),
        }, 0, 0);
        layout.SetColumnSpan(layout.GetControlFromPosition(0, 0)!, 2);
        layout.Controls.Add(_folder, 0, 1);
        layout.Controls.Add(browse, 1, 1);
        var checks = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Margin = new Padding(0, 8, 0, 8) };
        checks.Controls.AddRange([_raw, _jpeg, _sidecars, _stacks]);
        layout.Controls.Add(checks, 0, 2);
        layout.SetColumnSpan(checks, 2);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, ok]);
        layout.Controls.Add(buttons, 0, 3);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    public string Folder => _folder.Text.Trim();

    public void SaveTo(AppSettings settings)
    {
        settings.ExportFolder = Folder;
        settings.ExportRaw = _raw.Checked;
        settings.ExportJpeg = _jpeg.Checked;
        settings.ExportSidecars = _sidecars.Checked;
        settings.ExportStackSubfolders = _stacks.Checked;
    }
}
