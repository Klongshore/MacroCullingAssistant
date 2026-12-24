using System.Globalization;
using System.Text;
using MacroCull.Core.Decisions;
using MacroCull.Core.FileOps;
using MacroCull.Core.Grouping;
using MacroCull.Core.Library;
using MacroCull.Core.Session;

namespace MacroCull.App.Ui;

internal sealed class MainForm : Form
{
    private const string KeyHelp = """
        Moving around
          Left / Right        previous / next frame
          Up / Down           previous / next group (also Page Up / Page Down)
          Home / End          first / last frame of the group
          N                   next undecided frame

        Deciding (saved straight away as XMP sidecars; photos are never changed)
          P or K              keep
          X                   reject
          1 to 5              keep with that many stars
          0                   remove stars
          U                   clear the decision
          Shift+P / Shift+X   keep / reject the whole group
          A                   accept the suggestions for this group
          Ctrl+Shift+A        accept the suggestions for every undecided frame
          Ctrl+Z              undo the last decision

        Looking closely
          Z, Space or double-click   fit / 100% (centred on the sharpest area)
          Mouse wheel                zoom; drag to move around
          F                   focus peaking (red marks the crispest edges)
          R                   box around the sharpest area
          I                   show or hide the details panel

          Ctrl+O              open a folder or memory card
        """;

    private static readonly string[] Filters =
    [
        "All groups",
        "Undecided",
        "Focus stacks",
        "Bursts",
        "Single shots",
        "With suggested rejects",
    ];

    private readonly PhotoReader _reader = new();
    private readonly ImageLoader _loader;
    private readonly ThumbCache _thumbs = new();
    private readonly GroupList _groups = new() { Dock = DockStyle.Fill };
    private readonly FilmStrip _strip = new() { Dock = DockStyle.Fill };
    private readonly PreviewPanel _preview = new() { Dock = DockStyle.Fill };
    private readonly TextBox _info = new()
    {
        Dock = DockStyle.Right,
        Width = 320,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        BorderStyle = BorderStyle.None,
        BackColor = Style.Panel,
        ForeColor = Style.Text,
        TabStop = false,
    };

    private readonly ToolStripComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, ToolTipText = "Which groups to list" };
    private readonly ToolStripButton _subfolders = new("Subfolders") { CheckOnClick = true, ToolTipText = "Also look in subfolders (DCIM\\100CANON and so on)" };
    private readonly ToolStripButton _peakingButton = new("Peaking (F)") { CheckOnClick = true, ToolTipText = "Mark the crispest edges in red" };
    private readonly ToolStripButton _regionButton = new("Sharpest area (R)") { CheckOnClick = true, ToolTipText = "Box around the sharpest area" };
    private readonly ToolStripButton _zoomButton = new("Fit") { ToolTipText = "Switch between fit and 100% (Z)" };
    private readonly ToolStripButton _undoMoveButton = new("Undo move") { ToolTipText = "Put back the frames from the last move into _rejects" };
    private readonly ToolStripStatusLabel _stage = new() { Spring = false };
    private readonly ToolStripProgressBar _progress = new() { Visible = false, Width = 160 };
    private readonly ToolStripStatusLabel _counts = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _hint = new("Press ? for keys");

    private AppSettings _settings;
    private CullSession? _session;
    private CancellationTokenSource? _loadCts;
    private Task? _loadTask;
    private string? _restoreShotId;
    private bool _closing;

    public MainForm(AppSettings settings, string? startFolder)
    {
        _settings = settings;
        _loader = new ImageLoader(_reader);
        Text = AppInfo.Name;
        Icon = AppInfo.LoadIcon();
        StartPosition = FormStartPosition.CenterScreen;
        Size = LogicalToDeviceUnits(new Size(1500, 950));
        MinimumSize = LogicalToDeviceUnits(new Size(900, 600));
        BackColor = Style.Back;
        ForeColor = Style.Text;
        KeyPreview = false;
        AllowDrop = true;

        _groups.Thumbs = _thumbs;
        _strip.Thumbs = _thumbs;
        _preview.ShowRegion = true;
        _regionButton.Checked = true;
        _subfolders.Checked = settings.IncludeSubfolders;
        _filter.Items.AddRange(Filters);
        _filter.SelectedIndex = 0;

        BuildLayout();

        _groups.SelectedIndexChanged += (_, _) => OnGroupSelected();
        _strip.SelectedIndexChanged += (_, _) => ShowCurrentShot();
        _filter.SelectedIndexChanged += (_, _) => ApplyFilter(keepSelection: true);
        _subfolders.CheckedChanged += (_, _) =>
        {
            _settings.IncludeSubfolders = _subfolders.Checked;
            _settings.Save();
            if (_session is not null)
            {
                OpenFolder(_session.Folder);
            }
        };
        _peakingButton.CheckedChanged += (_, _) => _preview.ShowPeaking = _peakingButton.Checked;
        _regionButton.CheckedChanged += (_, _) => _preview.ShowRegion = _regionButton.Checked;
        _zoomButton.Click += (_, _) => _preview.ToggleZoom();
        _preview.ZoomChanged += (_, _) => _zoomButton.Text = _preview.ZoomText;

        UpdateCounts();
        Shown += (_, _) =>
        {
            var folder = startFolder ?? (Directory.Exists(_settings.LastFolder) ? _settings.LastFolder : null);
            if (folder is not null)
            {
                OpenFolder(folder);
            }
        };
    }

    private ShotGroup? CurrentGroup => _groups.SelectedGroup;

    private Shot? CurrentShot => _strip.SelectedShot;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (HandleKey(keyData))
        {
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths && (Directory.Exists(paths[0]) || File.Exists(paths[0])))
        {
            e.Effect = DragDropEffects.Link;
        }
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
        {
            var folder = Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0]);
            if (folder is not null)
            {
                OpenFolder(folder);
            }
        }
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_loadTask is { IsCompleted: false } && !_closing)
        {
            // Let the analysis stop and save what it has, then close.
            e.Cancel = true;
            _closing = true;
            _loadCts?.Cancel();
            try
            {
                await _loadTask;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            Close();
            return;
        }

        _settings.Save();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _loader.Dispose();
            _thumbs.Dispose();
            _loadCts?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void BuildLayout()
    {
        var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2), RenderMode = ToolStripRenderMode.System };
        var open = new ToolStripButton("Open folder…") { ToolTipText = "Open a folder or memory card (Ctrl+O)" };
        open.Click += (_, _) => ChooseFolder();
        var acceptGroup = new ToolStripButton("Accept suggestions (A)") { ToolTipText = "Use the suggested keep or reject for the undecided frames of this group" };
        acceptGroup.Click += (_, _) => AcceptGroupSuggestions();
        var acceptAll = new ToolStripButton("Accept all…") { ToolTipText = "Use the suggested keep or reject for every undecided frame" };
        acceptAll.Click += (_, _) => AcceptAllSuggestions();
        var copy = new ToolStripButton("Copy keepers…") { ToolTipText = "Copy the kept frames to another folder" };
        copy.Click += (_, _) => CopyKeepers();
        var move = new ToolStripButton("Move rejects…") { ToolTipText = "Move rejected frames into a _rejects folder (nothing is deleted)" };
        move.Click += (_, _) => MoveRejects();
        _undoMoveButton.Click += (_, _) => UndoMove();
        var settings = new ToolStripButton("Settings…");
        settings.Click += (_, _) => ShowSettings();
        var keys = new ToolStripButton("Keys (?)");
        keys.Click += (_, _) => ShowKeys();

        tools.Items.AddRange(
        [
            open, _subfolders, new ToolStripSeparator(), new ToolStripLabel("Show:"), _filter, new ToolStripSeparator(),
            acceptGroup, acceptAll, new ToolStripSeparator(), _zoomButton, _peakingButton, _regionButton, new ToolStripSeparator(),
            copy, move, _undoMoveButton, new ToolStripSeparator(), settings, keys,
        ]);

        var status = new StatusStrip { SizingGrip = true };
        status.Items.AddRange([_stage, _progress, _counts, _hint]);

        var previewArea = new Panel { Dock = DockStyle.Fill };
        previewArea.Controls.Add(_preview);
        previewArea.Controls.Add(new Splitter { Dock = DockStyle.Right, Width = 4, BackColor = Style.Back });
        previewArea.Controls.Add(_info);

        var right = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            FixedPanel = FixedPanel.Panel2,
            BackColor = Style.Back,
            SplitterWidth = 4,
        };
        right.Panel1.Controls.Add(previewArea);
        right.Panel2.Controls.Add(_strip);

        var main = new SplitContainer
        {
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel1,
            BackColor = Style.Back,
            SplitterWidth = 4,
        };
        main.Panel1.Controls.Add(_groups);
        main.Panel2.Controls.Add(right);

        Controls.Add(main);
        Controls.Add(tools);
        Controls.Add(status);

        Load += (_, _) =>
        {
            _info.Width = LogicalToDeviceUnits(320);
            SetSplitter(main, LogicalToDeviceUnits(300), main.Width);
            SetSplitter(right, right.Height - LogicalToDeviceUnits(210), right.Height);
        };
    }

    private static void SetSplitter(SplitContainer split, int distance, int length)
    {
        var max = length - split.Panel2MinSize - split.SplitterWidth;
        if (max > split.Panel1MinSize)
        {
            split.SplitterDistance = Math.Clamp(distance, split.Panel1MinSize, max);
        }
    }

    // ---------------------------------------------------------------- Opening and loading

    private void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose a folder or memory card with your photos",
            UseDescriptionForTitle = true,
            SelectedPath = _session?.Folder ?? _settings.LastFolder ?? string.Empty,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            OpenFolder(dialog.SelectedPath);
        }
    }

    private async void OpenFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            MessageBox.Show(this, $"Can't find the folder {folder}.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // Stop any analysis that is still running.
        if (_loadCts is not null)
        {
            await _loadCts.CancelAsync();
        }

        if (_loadTask is not null)
        {
            try
            {
                await _loadTask;
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
            {
            }
        }

        if (_session is not null && string.Equals(_session.Folder, folder, StringComparison.OrdinalIgnoreCase))
        {
            _restoreShotId ??= CurrentShot?.Id;
        }
        else
        {
            _restoreShotId = null;
        }

        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        _settings.LastFolder = folder;
        _settings.Save();

        _preview.Clear();
        _loader.Clear();
        _thumbs.Clear();
        _groups.Items.Clear();
        _strip.SetShots([], -1);
        _info.Text = string.Empty;

        var cache = OpenCache(folder);
        var session = new CullSession(folder, _settings.IncludeSubfolders, _reader, cache, _settings.ToGrouping(), _settings.ToSidecar());
        _session = session;
        Text = $"{folder} - {AppInfo.Name}";
        session.GroupsAdded += added =>
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            try
            {
                BeginInvoke(() => OnGroupsAdded(session, added));
            }
            catch (InvalidOperationException)
            {
                // The window is closing.
            }
        };

        var progress = new Progress<LoadProgress>(p =>
        {
            if (_session != session)
            {
                return;
            }

            _stage.Text = p.Total > 0 ? $"{p.Stage} {p.Done}/{p.Total}" : p.Stage + "…";
            _progress.Visible = p.Total > 0;
            if (p.Total > 0)
            {
                _progress.Maximum = p.Total;
                _progress.Value = Math.Min(p.Done, p.Total);
            }
        });

        var task = session.LoadAsync(progress, _loadCts.Token);
        _loadTask = task;
        try
        {
            await task;
            if (_session == session)
            {
                _stage.Text = session.Shots.Count == 0 ? "No CR3 or JPEG photos found" : "Ready";
                RestoreSelection();
            }
        }
        catch (OperationCanceledException)
        {
            if (_session == session)
            {
                _stage.Text = "Stopped";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_session == session)
            {
                _stage.Text = "Couldn't read the folder";
                MessageBox.Show(this, $"Couldn't read {folder}: {ex.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            if (_session == session)
            {
                _progress.Visible = false;
                UpdateCounts();
            }
        }
    }

    private static IAnalysisCache OpenCache(string folder)
    {
        try
        {
            return new AnalysisCache(Path.Combine(AppInfo.DataFolder, "cache"), folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new NoCache();
        }
    }

    private void OnGroupsAdded(CullSession session, IReadOnlyList<ShotGroup> added)
    {
        if (_session != session || IsDisposed)
        {
            return;
        }

        var first = _groups.Items.Count == 0;
        _groups.BeginUpdate();
        foreach (var group in added.Where(Matches))
        {
            _groups.Items.Add(group);
        }

        _groups.EndUpdate();
        if (_restoreShotId is not null && added.Any(g => g.Shots.Any(s => s.Id == _restoreShotId)))
        {
            RestoreSelection();
        }
        else if (first && _groups.Items.Count > 0 && _restoreShotId is null)
        {
            _groups.SelectedIndex = 0;
        }

        UpdateCounts();
    }

    private void RestoreSelection()
    {
        if (_restoreShotId is null)
        {
            if (_groups.SelectedIndex < 0 && _groups.Items.Count > 0)
            {
                _groups.SelectedIndex = 0;
            }

            return;
        }

        for (var i = 0; i < _groups.Items.Count; i++)
        {
            if (_groups.Items[i] is ShotGroup g)
            {
                var frame = g.Shots.ToList().FindIndex(s => s.Id == _restoreShotId);
                if (frame >= 0)
                {
                    _restoreShotId = null;
                    SelectGroup(i, frame);
                    return;
                }
            }
        }

        if (_loadTask is { IsCompleted: true })
        {
            _restoreShotId = null;
            if (_groups.Items.Count > 0 && _groups.SelectedIndex < 0)
            {
                _groups.SelectedIndex = 0;
            }
        }
    }

    // ---------------------------------------------------------------- Filtering and selection

    private bool Matches(ShotGroup group) => _filter.SelectedIndex switch
    {
        1 => group.HasUndecided,
        2 => group.Kind == GroupKind.FocusStack,
        3 => group.Kind == GroupKind.Burst,
        4 => group.Kind == GroupKind.Single,
        5 => group.Shots.Any(s => s.Suggestion.SuggestedPick == Pick.Reject && s.Decision.Pick == Pick.None),
        _ => true,
    };

    private void ApplyFilter(bool keepSelection)
    {
        if (_session is null)
        {
            return;
        }

        var keepShot = keepSelection ? CurrentShot : null;
        _groups.BeginUpdate();
        _groups.Items.Clear();
        foreach (var group in _session.Groups.Where(Matches))
        {
            _groups.Items.Add(group);
        }

        _groups.EndUpdate();
        if (keepShot is not null)
        {
            _restoreShotId = keepShot.Id;
            RestoreSelection();
            _restoreShotId = null;
        }

        if (_groups.SelectedIndex < 0 && _groups.Items.Count > 0)
        {
            _groups.SelectedIndex = 0;
        }
        else if (_groups.Items.Count == 0)
        {
            _strip.SetShots([], -1);
            _preview.ShowPlaceholder(null, null, "No groups match this filter");
            _info.Text = string.Empty;
        }
    }

    private int _pendingFrame;

    private void SelectGroup(int index, int frame)
    {
        if (index < 0 || index >= _groups.Items.Count)
        {
            return;
        }

        _pendingFrame = frame;
        if (_groups.SelectedIndex == index)
        {
            OnGroupSelected();
        }
        else
        {
            _groups.SelectedIndex = index;
        }
    }

    private void OnGroupSelected()
    {
        var group = CurrentGroup;
        if (group is null)
        {
            return;
        }

        var frame = _pendingFrame;
        _pendingFrame = 0;
        if (frame < 0)
        {
            frame = group.Shots.Count - 1;
        }

        _preview.RecenterOnNextImage();
        _strip.SetShots(group.Shots, frame);
        ShowCurrentShot();
    }

    private async void ShowCurrentShot()
    {
        var shot = CurrentShot;
        UpdateInfo();
        if (shot is null)
        {
            _preview.Clear();
            return;
        }

        var region = shot.Analysis?.Sharpness.PeakRegion;
        _preview.ShowPlaceholder(_thumbs.Get(shot), region,
            shot.AnalysisError is not null && shot.Thumbnail is null ? $"Can't show this photo: {shot.AnalysisError}" : null);

        PrefetchNeighbours(shot);
        DisplayImage? image;
        try
        {
            image = await _loader.Get(shot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OutOfMemoryException)
        {
            if (CurrentShot == shot)
            {
                _preview.ShowPlaceholder(_thumbs.Get(shot), region, $"Can't show this photo: {ex.Message}");
            }

            return;
        }

        if (CurrentShot != shot || IsDisposed)
        {
            return;
        }

        if (image is null)
        {
            _preview.ShowPlaceholder(_thumbs.Get(shot), region, "No full-size picture in this file");
        }
        else
        {
            _preview.ShowImage(image, region);
        }
    }

    private void PrefetchNeighbours(Shot shot)
    {
        var shots = _strip.Shots;
        var i = _strip.SelectedIndex;
        if (i + 1 < shots.Count)
        {
            _loader.Prefetch(shots[i + 1], shot.Id);
        }
        else if (_groups.SelectedIndex + 1 < _groups.Items.Count && _groups.Items[_groups.SelectedIndex + 1] is ShotGroup next)
        {
            _loader.Prefetch(next.Shots[0], shot.Id);
        }
    }

    // ---------------------------------------------------------------- Keys

    private bool HandleKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        var shift = (keyData & Keys.Shift) != 0;
        var ctrl = (keyData & Keys.Control) != 0;
        var alt = (keyData & Keys.Alt) != 0;
        if (alt)
        {
            return false;
        }

        if (ctrl)
        {
            switch (key)
            {
                case Keys.O:
                    ChooseFolder();
                    return true;
                case Keys.Z:
                    UndoDecision();
                    return true;
                case Keys.A when shift:
                    AcceptAllSuggestions();
                    return true;
                default:
                    return false;
            }
        }

        var shot = CurrentShot;
        switch (key)
        {
            case Keys.Right:
                Step(1);
                return true;
            case Keys.Left:
                Step(-1);
                return true;
            case Keys.Down:
            case Keys.Next:
                MoveGroup(1, 0);
                return true;
            case Keys.Up:
            case Keys.PageUp:
                MoveGroup(-1, 0);
                return true;
            case Keys.Home:
                _strip.Select(0);
                return true;
            case Keys.End:
                _strip.Select(_strip.Shots.Count - 1);
                return true;
            case Keys.N:
                NextUndecided();
                return true;
            case Keys.P:
            case Keys.K:
                if (shift)
                {
                    DecideGroup(Decision.Keep());
                }
                else if (shot is not null)
                {
                    Decide(shot, shot.Decision.Pick == Pick.Keep ? shot.Decision : Decision.Keep());
                }

                return true;
            case Keys.X:
                if (shift)
                {
                    DecideGroup(Decision.Reject());
                }
                else if (shot is not null)
                {
                    Decide(shot, Decision.Reject());
                }

                return true;
            case Keys.U:
                if (shot is not null)
                {
                    Decide(shot, Decision.None, advance: false);
                }

                return true;
            case >= Keys.D1 and <= Keys.D5 when !shift:
            case >= Keys.NumPad1 and <= Keys.NumPad5:
                if (shot is not null)
                {
                    var stars = key >= Keys.NumPad1 ? key - Keys.NumPad0 : key - Keys.D0;
                    Decide(shot, Decision.Keep(stars));
                }

                return true;
            case Keys.D0 when !shift:
            case Keys.NumPad0:
                if (shot is not null && shot.Decision.Pick == Pick.Keep)
                {
                    Decide(shot, Decision.Keep(0), advance: false);
                }

                return true;
            case Keys.A:
                AcceptGroupSuggestions();
                return true;
            case Keys.Z:
            case Keys.Space:
                _preview.ToggleZoom();
                return true;
            case Keys.F:
                _peakingButton.Checked = !_peakingButton.Checked;
                return true;
            case Keys.R:
                _regionButton.Checked = !_regionButton.Checked;
                return true;
            case Keys.I:
                _info.Visible = !_info.Visible;
                return true;
            case Keys.OemQuestion:
            case Keys.F1:
                ShowKeys();
                return true;
            default:
                return false;
        }
    }

    private void Step(int delta)
    {
        var next = _strip.SelectedIndex + delta;
        if (next >= 0 && next < _strip.Shots.Count)
        {
            _strip.Select(next);
        }
        else
        {
            MoveGroup(delta, delta > 0 ? 0 : -1);
        }
    }

    private void MoveGroup(int delta, int frame)
    {
        var index = _groups.SelectedIndex + delta;
        if (index >= 0 && index < _groups.Items.Count)
        {
            SelectGroup(index, frame);
        }
    }

    private void NextUndecided()
    {
        var gi = Math.Max(0, _groups.SelectedIndex);
        var fi = _strip.SelectedIndex + 1;
        for (var n = 0; n <= _groups.Items.Count; n++)
        {
            var index = (gi + n) % Math.Max(1, _groups.Items.Count);
            if (_groups.Items.Count == 0 || _groups.Items[index] is not ShotGroup group)
            {
                return;
            }

            var start = n == 0 ? fi : 0;
            for (var f = start; f < group.Shots.Count; f++)
            {
                if (group.Shots[f].Decision.Pick == Pick.None)
                {
                    SelectGroup(index, f);
                    return;
                }
            }
        }

        _stage.Text = "Every listed frame has a decision";
    }

    // ---------------------------------------------------------------- Decisions

    private void Decide(Shot shot, Decision decision, bool advance = true)
    {
        Apply([(shot, decision)]);
        if (advance && _settings.AutoAdvance)
        {
            Step(1);
        }
    }

    private void DecideGroup(Decision decision)
    {
        if (CurrentGroup is not { } group)
        {
            return;
        }

        Apply(group.Shots.Select(s => (s, s.Decision.Pick == decision.Pick ? s.Decision : decision)));
        if (_settings.AutoAdvance)
        {
            MoveGroup(1, 0);
        }
    }

    private void AcceptGroupSuggestions()
    {
        if (CurrentGroup is not { } group)
        {
            return;
        }

        var changes = CullSession.SuggestedDecisions([group]).ToList();
        if (changes.Count == 0)
        {
            _stage.Text = "No suggestions left to accept in this group";
            return;
        }

        Apply(changes);
        if (_settings.AutoAdvance)
        {
            MoveGroup(1, 0);
        }
    }

    private void AcceptAllSuggestions()
    {
        if (_session is null)
        {
            return;
        }

        var changes = CullSession.SuggestedDecisions(_session.Groups).ToList();
        if (changes.Count == 0)
        {
            MessageBox.Show(this, "There are no suggestions left for undecided frames.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var keeps = changes.Count(c => c.Decision.Pick == Pick.Keep);
        var rejects = changes.Count - keeps;
        var stillLoading = _loadTask is { IsCompleted: false } ? "\n\nSome photos are still being checked; they are left undecided." : string.Empty;
        var answer = MessageBox.Show(this,
            $"Mark {keeps} frame{Plural(keeps)} as keep and {rejects} as reject, as suggested?\n\nFrames you already decided are left alone. This only writes XMP sidecars; your photos are not changed, and Ctrl+Z undoes it.{stillLoading}",
            AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.OK)
        {
            Apply(changes);
        }
    }

    private void UndoDecision()
    {
        if (_session is not { CanUndo: true })
        {
            _stage.Text = "Nothing to undo";
            return;
        }

        ShowErrors(_session.Undo());
        RefreshAfterDecision();
        _stage.Text = "Undone";
    }

    private void Apply(IEnumerable<(Shot Shot, Decision Decision)> changes)
    {
        if (_session is null)
        {
            return;
        }

        ShowErrors(_session.Decide(changes));
        RefreshAfterDecision();
    }

    private void RefreshAfterDecision()
    {
        _strip.Invalidate();
        _groups.Invalidate();
        UpdateInfo();
        UpdateCounts();
    }

    private void ShowErrors(IReadOnlyList<string> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        _stage.Text = "Couldn't save some decisions";
        var text = string.Join("\n", errors.Take(6)) + (errors.Count > 6 ? $"\n…and {errors.Count - 6} more" : string.Empty);
        MessageBox.Show(this, "These decisions couldn't be saved:\n\n" + text, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ---------------------------------------------------------------- Copy, move, undo move

    private bool StillLoading(string what)
    {
        if (_loadTask is { IsCompleted: false })
        {
            MessageBox.Show(this, $"Please wait until every photo has been checked before you {what}.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        return false;
    }

    private async void CopyKeepers()
    {
        if (_session is null || StillLoading("copy keepers"))
        {
            return;
        }

        var keepers = _session.Shots.Count(s => s.Decision.Pick == Pick.Keep);
        if (keepers == 0)
        {
            MessageBox.Show(this, "No frames are marked keep yet.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var form = new ExportForm(_settings, keepers);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        form.SaveTo(_settings);
        _settings.Save();
        var destination = form.Folder;
        if (IsInside(destination, _session.Folder))
        {
            MessageBox.Show(this, "Choose a folder outside the one you're culling, so the copies don't show up as new photos.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var plan = KeeperExporter.Plan(_session.Groups, destination, _settings.ToExport());
        _stage.Text = "Copying keepers…";
        _progress.Visible = true;
        _progress.Maximum = Math.Max(1, plan.Count);
        _progress.Value = 0;
        var progress = new Progress<int>(n => _progress.Value = Math.Min(n, _progress.Maximum));
        FileOpResult result;
        try
        {
            result = await Task.Run(() => KeeperExporter.Execute(plan, progress));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _progress.Visible = false;
            MessageBox.Show(this, $"Couldn't copy to {destination}: {ex.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _progress.Visible = false;
        _stage.Text = $"Copied {result.Done.Count} file{Plural(result.Done.Count)}";
        var message = new StringBuilder($"Copied {result.Done.Count} file{Plural(result.Done.Count)} to {destination}.");
        if (result.Skipped > 0)
        {
            message.Append(CultureInfo.CurrentCulture, $"\n{result.Skipped} were already there and were left as they are.");
        }

        AppendFailures(message, result);
        MessageBox.Show(this, message.ToString(), AppInfo.Name, MessageBoxButtons.OK, result.Failed.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private async void MoveRejects()
    {
        if (_session is null || StillLoading("move rejects"))
        {
            return;
        }

        var rejects = _session.Shots.Where(s => s.Decision.Pick == Pick.Reject).ToList();
        if (rejects.Count == 0)
        {
            MessageBox.Show(this, "No frames are marked reject.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var plan = RejectMover.Plan(rejects);
        var answer = MessageBox.Show(this,
            $"Move {rejects.Count} rejected frame{Plural(rejects.Count)} ({plan.Count} file{Plural(plan.Count)}, with their sidecars) into a folder called {FolderScanner.RejectsFolderName} next to them?\n\n" +
            "Nothing is deleted. You can put them back with Undo move, or delete the folder yourself later.",
            AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.OK)
        {
            return;
        }

        _preview.Clear();
        _loader.Clear();
        var mover = new RejectMover(Path.Combine(AppInfo.DataFolder, "moves"));
        _stage.Text = "Moving rejects…";
        FileOpResult result;
        try
        {
            result = await Task.Run(() => mover.Execute(plan));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Couldn't move the rejects: {ex.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            OpenFolder(_session.Folder);
            return;
        }

        var message = new StringBuilder($"Moved {result.Done.Count} file{Plural(result.Done.Count)} into {FolderScanner.RejectsFolderName}.");
        AppendFailures(message, result);
        MessageBox.Show(this, message.ToString(), AppInfo.Name, MessageBoxButtons.OK, result.Failed.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        OpenFolder(_session.Folder);
    }

    private async void UndoMove()
    {
        var mover = new RejectMover(Path.Combine(AppInfo.DataFolder, "moves"));
        var journal = mover.LatestJournal();
        if (journal is null)
        {
            MessageBox.Show(this, "There is no move to put back.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var when = File.GetLastWriteTime(journal).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var answer = MessageBox.Show(this, $"Put back the frames moved into {FolderScanner.RejectsFolderName} on {when}?", AppInfo.Name,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK)
        {
            return;
        }

        _preview.Clear();
        _loader.Clear();
        FileOpResult result;
        try
        {
            result = await Task.Run(() => mover.Undo(journal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, $"Couldn't put the frames back: {ex.Message}", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var message = new StringBuilder($"Put back {result.Done.Count} file{Plural(result.Done.Count)}.");
        AppendFailures(message, result);
        MessageBox.Show(this, message.ToString(), AppInfo.Name, MessageBoxButtons.OK, result.Failed.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        if (_session is not null)
        {
            OpenFolder(_session.Folder);
        }
    }

    private static void AppendFailures(StringBuilder message, FileOpResult result)
    {
        if (result.Failed.Count == 0)
        {
            return;
        }

        message.Append(CultureInfo.CurrentCulture, $"\n\n{result.Failed.Count} couldn't be done:");
        foreach (var (move, error) in result.Failed.Take(6))
        {
            message.Append(CultureInfo.CurrentCulture, $"\n{Path.GetFileName(move.From)}: {error}");
        }

        if (result.Failed.Count > 6)
        {
            message.Append(CultureInfo.CurrentCulture, $"\n…and {result.Failed.Count - 6} more");
        }
    }

    private static bool IsInside(string path, string folder)
    {
        try
        {
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- Settings, keys, info

    private void ShowSettings()
    {
        using var form = new SettingsForm(_settings);
        if (form.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var before = _settings;
        _settings = form.Result;
        _settings.Save();
        if (_session is not null)
        {
            _session.SidecarOptions = _settings.ToSidecar();
        }

        if (before.IncludeSubfolders != _settings.IncludeSubfolders)
        {
            _subfolders.Checked = _settings.IncludeSubfolders;
        }
    }

    private void ShowKeys()
    {
        using var form = new Form
        {
            Text = "Keys - " + AppInfo.Name,
            Icon = AppInfo.LoadIcon(),
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = LogicalToDeviceUnits(new Size(620, 600)),
        };
        var text = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font(FontFamily.GenericMonospace, 10f),
            Text = KeyHelp.ReplaceLineEndings(Environment.NewLine),
            BorderStyle = BorderStyle.None,
        };
        var close = new Button { Text = "Close", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK, Height = LogicalToDeviceUnits(34) };
        form.Controls.Add(text);
        form.Controls.Add(close);
        form.AcceptButton = close;
        form.CancelButton = close;
        form.Shown += (_, _) => text.Select(0, 0);
        form.ShowDialog(this);
    }

    private void UpdateCounts()
    {
        if (_session is null)
        {
            _counts.Text = "Open a folder or memory card to start (Ctrl+O), or drop a folder here.";
            return;
        }

        var shots = _session.Shots;
        var keep = shots.Count(s => s.Decision.Pick == Pick.Keep);
        var reject = shots.Count(s => s.Decision.Pick == Pick.Reject);
        var groups = _session.Groups.Count;
        _counts.Text = $"{shots.Count} photo{Plural(shots.Count)} in {groups} group{Plural(groups)}   ·   {keep} keep   ·   {reject} reject   ·   {shots.Count - keep - reject} undecided";
    }

    private void UpdateInfo()
    {
        var shot = CurrentShot;
        if (shot is null)
        {
            _info.Text = string.Empty;
            return;
        }

        var nl = Environment.NewLine;
        var sb = new StringBuilder();
        var group = CurrentGroup;
        if (group is not null)
        {
            sb.Append(CultureInfo.CurrentCulture, $"{group.Title}, frame {_strip.SelectedIndex + 1}{nl}");
            if (group.Kind == GroupKind.FocusStack && group.StackReason is not null)
            {
                sb.Append(CultureInfo.CurrentCulture, $"Why a stack: {group.StackReason}{nl}");
            }

            if (group.Shots.Count > 1)
            {
                sb.Append(CultureInfo.CurrentCulture, $"Spans {group.Duration.TotalSeconds:0.#} s{nl}");
            }

            sb.Append(nl);
        }

        sb.Append(CultureInfo.CurrentCulture, $"Suggestion: {Style.VerdictText(shot.Suggestion.Verdict)}{nl}");
        foreach (var reason in shot.Suggestion.Reasons)
        {
            sb.Append(CultureInfo.CurrentCulture, $"  • {reason}{nl}");
        }

        sb.Append(CultureInfo.CurrentCulture, $"Your decision: {Style.DecisionText(shot.Decision)}{nl}{nl}");

        if (shot.Analysis is { } a)
        {
            sb.Append(CultureInfo.CurrentCulture, $"Sharpness: {a.Sharpness.Score:0} of 100{nl}");
            sb.Append(CultureInfo.CurrentCulture, $"Area in focus: {a.Sharpness.InFocusFraction * 100:0}% of the detailed area{nl}");
            sb.Append(CultureInfo.CurrentCulture, $"Motion streaking: {MotionText(a.Sharpness.MotionCoherence)}{nl}");
            sb.Append(CultureInfo.CurrentCulture, $"Blown highlights: {a.Exposure.HighlightClip * 100:0.0}%   Crushed shadows: {a.Exposure.ShadowClip * 100:0.0}%{nl}{nl}");
        }
        else if (shot.AnalysisError is not null)
        {
            sb.Append(CultureInfo.CurrentCulture, $"Couldn't check this photo: {shot.AnalysisError}{nl}{nl}");
        }
        else
        {
            sb.Append(CultureInfo.CurrentCulture, $"Still checking sharpness…{nl}{nl}");
        }

        var m = shot.Metadata;
        sb.Append(CultureInfo.CurrentCulture, $"{shot.DisplayName}{nl}");
        sb.Append(CultureInfo.CurrentCulture, $"{Path.GetDirectoryName(shot.PrimaryPath)}{nl}");
        if (m.CaptureTime is { } t)
        {
            sb.Append(CultureInfo.CurrentCulture, $"Taken {t.ToString("yyyy-MM-dd HH:mm:ss.ff", CultureInfo.InvariantCulture)}{nl}");
        }

        AppendIf(sb, m.Model, "Camera");
        AppendIf(sb, m.Lens, "Lens");
        AppendIf(sb, m.ExposureSummary, "Exposure");
        if (m.FlashFired is { } flash)
        {
            sb.Append(CultureInfo.CurrentCulture, $"Flash: {(flash ? "fired" : "did not fire")}{nl}");
        }

        if (m.FocusDistanceUpper is { } fd)
        {
            sb.Append(CultureInfo.CurrentCulture, $"Focus distance: {(double.IsInfinity(fd) ? "infinity" : $"{fd:0.000} m")}{nl}");
        }

        if (m.FocusBracketing == true)
        {
            sb.Append(CultureInfo.CurrentCulture, $"Camera focus bracketing: on{(m.FocusBracketingImageCount is { } n ? $", {n} shots" : string.Empty)}{(m.FocusBracketingIncrement is { } inc ? $", step {inc}" : string.Empty)}{nl}");
        }

        if (m.SequenceNumber is { } seq && seq > 0)
        {
            sb.Append(CultureInfo.CurrentCulture, $"Frame in drive sequence: {seq}{nl}");
        }

        _info.Text = sb.ToString();
    }

    private static void AppendIf(StringBuilder sb, string? value, string label)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            sb.Append(CultureInfo.CurrentCulture, $"{label}: {value}{Environment.NewLine}");
        }
    }

    private static string MotionText(double coherence) => coherence switch
    {
        < 0.08 => "none seen",
        < 0.15 => "slight",
        < 0.3 => "noticeable",
        _ => "strong",
    };

    private static string Plural(int n) => n == 1 ? string.Empty : "s";
}
