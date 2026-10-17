using System.ComponentModel;

namespace FreightCopilot;

// The checklist of a contract run. It follows the run by itself: the current stop is the first one with work left,
// and the time from finishing one stop to finishing the next is learned as that leg's door-to-door time. Rows are
// ticked by hand, from the tablet or from the game log; a ticked Load row means all of its cargo is on board and a
// ticked Unload row that it is off the ship again.
public sealed class ExecutionForm : Form
{
    // A leg that took longer than this was interrupted (a break, a crash), so it teaches nothing.
    private static readonly TimeSpan LongestLeg = TimeSpan.FromHours(3);

    private readonly ManifestResult _manifest;
    private readonly ShipProfile _ship;
    private readonly TravelTimeDatabase _travelTimes;
    private readonly ExecutionProgress _progress;
    private readonly Action<ExecutionProgress> _save;
    private readonly BindingList<ExecutionTaskRow> _tasks;
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
    private readonly Label _current = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 15), ForeColor = Color.White };
    private readonly Label _summary = new() { AutoSize = true, ForeColor = Color.FromArgb(188, 204, 220) };
    private readonly Label _timer = new() { AutoSize = true, ForeColor = Color.FromArgb(255, 206, 112) };
    private readonly Button _completeStop = new() { Text = "Tick everything at this stop", AutoSize = true };
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };
    private string _learned = "";

    public ExecutionForm(ManifestResult manifest, ShipProfile ship, TravelTimeDatabase travelTimes,
        ExecutionProgress progress, Action<ExecutionProgress> save)
    {
        _manifest = manifest;
        _ship = ship;
        _travelTimes = travelTimes;
        _progress = progress;
        _save = save;
        _tasks = new BindingList<ExecutionTaskRow>(BuildTasks(manifest, progress));

        Text = "Freight Planner — Flight Execution";
        Width = 1240;
        Height = 780;
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 10);

        var header = new Panel { Dock = DockStyle.Top, Height = 100, BackColor = Color.FromArgb(20, 31, 46) };
        _current.Location = new Point(20, 12);
        _summary.Location = new Point(22, 48);
        _timer.Location = new Point(22, 72);
        header.Controls.AddRange([_current, _summary, _timer]);

        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Done", HeaderText = "Done", DataPropertyName = nameof(ExecutionTaskRow.Done), Width = 52 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Stop", DataPropertyName = nameof(ExecutionTaskRow.Stop), Width = 55, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Action", DataPropertyName = nameof(ExecutionTaskRow.Action), Width = 85, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Details", DataPropertyName = nameof(ExecutionTaskRow.Details), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "SCU", DataPropertyName = nameof(ExecutionTaskRow.RequiredDisplay), Width = 80, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Status", DataPropertyName = nameof(ExecutionTaskRow.Status), Width = 100, ReadOnly = true });
        _grid.DataSource = _tasks;
        _grid.DataError += (_, _) => { };
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) SaveRow(_grid.Rows[e.RowIndex].DataBoundItem as ExecutionTaskRow); };
        _grid.CellFormatting += (_, e) => FormatRow(e.RowIndex);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 62, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10), BackColor = Color.White };
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        _completeStop.Click += (_, _) => CompleteCurrentStop();
        footer.Controls.AddRange([close, _completeStop]);

        Controls.Add(_grid);
        Controls.Add(footer);
        Controls.Add(header);
        _clock.Tick += (_, _) => UpdateHeader();
        _clock.Start();
        FormClosed += (_, _) => { _clock.Stop(); Persist(); };
        Follow(learn: false);
        UpdateHeader();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Stop();
            _clock.Dispose();
        }
        base.Dispose(disposing);
    }

    // Picks up ticks made elsewhere (the game log, the tablet) in the progress this window shares with the main window.
    public void ReloadProgress()
    {
        _grid.EndEdit();
        foreach (var row in _tasks) row.Done = _progress.CompletedTasks.GetValueOrDefault(row.Key);
        Changed();
    }

    private void SaveRow(ExecutionTaskRow? row)
    {
        if (row is null) return;
        _progress.CompletedTasks[row.Key] = row.Done;
        Changed();
    }

    private void Changed()
    {
        Follow(learn: true);
        Persist();
        _grid.Refresh();
        UpdateHeader();
    }

    // Moves the current stop to the first one with work left. Finishing the stop the run was at starts the clock
    // for the next leg; finishing that next stop records the leg. Catching up several stops at once (the log
    // after a restart) or going back (a tick removed) records nothing.
    private void Follow(bool learn)
    {
        var route = _manifest.LocalRoute;
        if (route.Count == 0) return;
        var open = _tasks.Where(x => !x.Done).Select(x => Math.Max(0, x.StopIndex)).DefaultIfEmpty(route.Count).Min();
        var at = _progress.CurrentStopIndex;
        _progress.CurrentStopCompleted = open >= route.Count;
        if (open == at) return;

        if (learn && open == at + 1 && _progress.LegStartedAtUtc is { } started &&
            _progress.TimingTo.Equals(route[at], StringComparison.Ordinal) && DateTime.UtcNow - started is var elapsed && elapsed <= LongestLeg)
        {
            var minutes = Math.Max(1, (int)Math.Round(elapsed.TotalMinutes));
            var result = _travelTimes.RecordObservation(_progress.TimingFrom, _progress.TimingTo, minutes, _ship.Name);
            _learned = $"Learned {ManifestOptimizer.MapLocationLabel(_progress.TimingFrom)} → {ManifestOptimizer.MapLocationLabel(_progress.TimingTo)}: " +
                       $"{minutes} min (average {result.Minutes} min from {result.SampleCount} run(s))";
        }
        if (learn && open == at + 1 && open < route.Count)
            (_progress.TimingFrom, _progress.TimingTo, _progress.LegStartedAtUtc) = (route[at], route[open], DateTime.UtcNow);
        else
            (_progress.TimingFrom, _progress.TimingTo, _progress.LegStartedAtUtc) = ("", "", null);
        _progress.CurrentStopIndex = Math.Min(open, route.Count - 1);
    }

    private void CompleteCurrentStop()
    {
        _grid.EndEdit();
        var stop = _progress.CurrentStopIndex;
        if (stop == 0 && _tasks.Any(x => x.Action == "Accept" && !x.Done) &&
            MessageBox.Show("Not every contract is ticked as accepted. Tick them as accepted too?", "Contracts not confirmed",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        foreach (var task in _tasks.Where(x => Math.Max(0, x.StopIndex) == stop))
        {
            task.Done = true;
            _progress.CompletedTasks[task.Key] = true;
        }
        Changed();
    }

    private void UpdateHeader()
    {
        var route = _manifest.LocalRoute;
        if (route.Count == 0) return;
        var index = Math.Clamp(_progress.CurrentStopIndex, 0, route.Count - 1);
        var done = _tasks.All(x => x.Done);
        _current.Text = done ? "RUN COMPLETE" : $"STOP {index + 1}/{route.Count} — {ManifestOptimizer.MapLocationLabel(route[index])}";
        var notLoaded = _tasks.Where(x => x.Action == "Load" && !x.Done).Sum(x => x.RequiredScu);
        var offloaded = _tasks.Where(x => x.Action is "Unload" or "Deliver" && x.Done).Select(x => x.Leg).ToHashSet();
        var onboard = _tasks.Where(x => x.Action == "Load" && x.Done).Sum(x => x.RequiredScu) -
                      _tasks.Where(x => x.Action == "Unload" && offloaded.Contains(x.Leg)).Sum(x => x.RequiredScu);
        _summary.Text = $"On board: {Math.Max(0, onboard):N0} SCU  •  Not yet loaded: {notLoaded:N0} SCU  •  {_tasks.Count(x => x.Done)}/{_tasks.Count} checklist items complete";
        _summary.ForeColor = notLoaded > 0 && !done ? Color.FromArgb(255, 206, 112) : Color.FromArgb(124, 211, 177);
        _timer.Text = _progress.LegStartedAtUtc is { } started && !done
            ? $"Flying {ManifestOptimizer.MapLocationLabel(_progress.TimingFrom)} → {ManifestOptimizer.MapLocationLabel(_progress.TimingTo)} — {DateTime.UtcNow - started:hh\\:mm\\:ss}"
            : _learned;
        _completeStop.Enabled = !done;
    }

    private void FormatRow(int rowIndex)
    {
        if (rowIndex < 0 || _grid.Rows[rowIndex].DataBoundItem is not ExecutionTaskRow row) return;
        _grid.Rows[rowIndex].DefaultCellStyle.BackColor = row.Done ? Color.Honeydew :
            Math.Max(0, row.StopIndex) == _progress.CurrentStopIndex ? Color.LemonChiffon : Color.White;
    }

    private void Persist()
    {
        foreach (var row in _tasks)
        {
            _progress.CompletedTasks[row.Key] = row.Done;
            // A ticked Load row is the whole leg on board; the tablet and older saves still read the SCU.
            if (row.Action == "Load") _progress.LoadedScu[row.Key] = row.Done ? row.RequiredScu : 0;
        }
        _save(_progress);
    }

    private static List<ExecutionTaskRow> BuildTasks(ManifestResult manifest, ExecutionProgress progress)
    {
        var rows = new List<ExecutionTaskRow>();
        foreach (var contract in manifest.Contracts.OrderByDescending(x => x.Reward))
        {
            var fp = ContractIdentity.Fingerprint(contract);
            rows.Add(Make($"accept|{fp}", -1, "Accept", $"{contract.Reward:N0} aUEC — {contract.Title}", 0));
            if (!manifest.IsMultiTrip)
            {
                for (var cargoIndex = 0; cargoIndex < contract.Cargo.Count; cargoIndex++)
                    AddLeg(contract, $"{fp}|{cargoIndex}", "", contract.Cargo[cargoIndex], contract.Cargo[cargoIndex].Scu, 0, "");
                continue;
            }
            // Each trip has its own rows for the part of a leg it carries. The game log only knows the whole leg and
            // calls it picked up after the first part is delivered, so only a delivered leg ticks every trip.
            foreach (var trip in manifest.Trips)
                foreach (var part in trip.Cargo.Where(x => ReferenceEquals(x.Contract, contract)))
                    AddLeg(contract, $"{fp}|{part.LegIndex}|trip{trip.Number}", $"{fp}|{part.LegIndex}", contract.Cargo[part.LegIndex], part.Scu,
                        trip.FirstStop, $"Trip {trip.Number}/{manifest.Trips.Count}: ");
        }
        foreach (var row in rows)
            row.Done = progress.CompletedTasks.GetValueOrDefault(row.Key) ||
                       row.WholeLeg.Length > 0 && progress.CompletedTasks.GetValueOrDefault($"deliver|{row.WholeLeg}");
        // Checklists saved before there were Unload rows: a delivered leg was unloaded.
        foreach (var row in rows.Where(x => x.Action == "Unload" && !progress.CompletedTasks.ContainsKey(x.Key)))
            row.Done |= progress.CompletedTasks.GetValueOrDefault($"deliver|{row.Leg}");
        return rows.OrderBy(x => x.StopIndex).ThenBy(x => ActionOrder(x.Action)).ToList();

        void AddLeg(ContractScan contract, string identity, string wholeLeg, CargoLeg leg, int scu, int from, string trip)
        {
            var pickupIndex = FindStop(manifest.LocalRoute, leg.Pickup, from);
            var deliveryIndex = FindStop(manifest.LocalRoute, leg.Destination, Math.Max(0, pickupIndex + 1));
            var crates = CratePlanner.Describe(scu, contract.MaxContainerScu);
            rows.Add(Make($"collect|{identity}", pickupIndex, "Collect", $"{trip}{scu} SCU {leg.Commodity} for {ManifestOptimizer.MapLocationLabel(leg.Destination)}", scu, identity, wholeLeg));
            rows.Add(Make($"load|{identity}", pickupIndex, "Load", $"{trip}{leg.Commodity} — crates {crates}", scu, identity, wholeLeg));
            rows.Add(Make($"unload|{identity}", deliveryIndex, "Unload", $"{trip}{leg.Commodity} — crates {crates}", scu, identity, wholeLeg));
            rows.Add(Make($"deliver|{identity}", deliveryIndex, "Deliver", $"{trip}{scu} SCU {leg.Commodity}", scu, identity, wholeLeg));
        }

        ExecutionTaskRow Make(string key, int stop, string action, string details, int required, string leg = "", string wholeLeg = "") => new()
        {
            Key = key, StopIndex = stop, Stop = stop < 0 ? "—" : (stop + 1).ToString(), Action = action, Details = details, RequiredScu = required,
            Leg = leg, WholeLeg = wholeLeg
        };
    }

    private static int FindStop(IReadOnlyList<string> route, string location, int start)
    {
        var target = ManifestOptimizer.NormalizeLocation(location.Split(" + ", StringSplitOptions.TrimEntries)[0]);
        for (var i = Math.Max(0, start); i < route.Count; i++)
            if (ManifestOptimizer.NormalizeLocation(route[i]) == target) return i;
        return Math.Clamp(start, 0, Math.Max(0, route.Count - 1));
    }

    private static int ActionOrder(string action) => action switch { "Accept" => 0, "Unload" => 1, "Deliver" => 2, "Collect" => 3, "Load" => 4, _ => 5 };

    private sealed class ExecutionTaskRow
    {
        public string Key { get; set; } = "";
        // The contract and cargo leg the row belongs to; empty for an Accept row.
        public string Leg { get; set; } = "";
        // On a multi-trip run, the whole leg this trip's part belongs to: the key the game log ticks.
        public string WholeLeg { get; set; } = "";
        public int StopIndex { get; set; }
        public string Stop { get; set; } = "";
        public string Action { get; set; } = "";
        public string Details { get; set; } = "";
        public int RequiredScu { get; set; }
        public string RequiredDisplay => RequiredScu > 0 ? $"{RequiredScu} SCU" : "";
        public bool Done { get; set; }
        public string Status => Done ? "Done" : "Pending";
    }
}

// Asked when a contract run starts: which of its contracts have been accepted in the game. Contracts the game log
// has already seen accepted come pre-ticked. Unticked ones stay as open Accept rows on the checklist.
public sealed class AcceptContractsForm : Form
{
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly List<string> _keys = [];

    public AcceptContractsForm(ManifestResult manifest, ExecutionProgress progress)
    {
        Text = "Freight Planner — Accept contracts";
        Width = 640;
        Height = 380;
        MinimumSize = new Size(480, 260);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 10);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        foreach (var contract in manifest.Contracts.OrderByDescending(x => x.Reward))
        {
            var key = $"accept|{ContractIdentity.Fingerprint(contract)}";
            _keys.Add(key);
            _list.Items.Add($"{contract.Reward:N0} aUEC — {contract.Title}", progress.CompletedTasks.GetValueOrDefault(key));
        }

        var intro = new Label
        {
            Dock = DockStyle.Top, AutoSize = false, Height = 52, Padding = new Padding(10, 10, 10, 0),
            Text = "Tick each contract you have accepted in the game before you fly. Contracts the game log has seen accepted are already ticked."
        };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var start = new Button { Text = "Start run", AutoSize = true, DialogResult = DialogResult.OK };
        var all = new Button { Text = "Tick all", AutoSize = true };
        all.Click += (_, _) => { for (var i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, true); };
        footer.Controls.AddRange([cancel, start, all]);
        AcceptButton = start;
        CancelButton = cancel;

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 4) };
        body.Controls.Add(_list);
        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(intro);
    }

    // The ticks as chosen, written into progress.
    public void Apply(ExecutionProgress progress)
    {
        for (var i = 0; i < _keys.Count; i++) progress.CompletedTasks[_keys[i]] = _list.GetItemChecked(i);
    }
}
