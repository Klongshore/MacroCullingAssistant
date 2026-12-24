namespace MacroCull.App.Ui;

internal sealed class SettingsForm : Form
{
    public SettingsForm(AppSettings settings)
    {
        Result = settings.Clone();
        Text = "Settings";
        Icon = AppInfo.LoadIcon();
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(560, 560);

        var grid = new PropertyGrid
        {
            Dock = DockStyle.Fill,
            SelectedObject = Result,
            ToolbarVisible = false,
            PropertySort = PropertySort.Categorized,
            HelpVisible = true,
        };

        var note = new Label
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(8, 8, 8, 0),
            Text = "Grouping and sharpness changes take effect the next time a folder is opened. Saving options apply to the next decision you make.",
        };

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        var defaults = new Button { Text = "Defaults", Width = 90 };
        defaults.Click += (_, _) =>
        {
            var fresh = new AppSettings
            {
                LastFolder = Result.LastFolder,
                ExportFolder = Result.ExportFolder,
            };
            Result = fresh;
            grid.SelectedObject = Result;
        };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        buttons.Controls.AddRange([cancel, ok, defaults]);
        Controls.Add(grid);
        Controls.Add(note);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    public AppSettings Result { get; private set; }
}
