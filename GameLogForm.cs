namespace FreightCopilot;

// What Freight Planner has read from Game.log: the contracts it follows, the kiosk trades it saw and what it did
// with them. Contracts the game has not announced since a restart wait here for the player's answer; nothing in
// this window pops up while the game is in front.
public sealed class GameLogForm : Form
{
    private readonly GameLogTracker _tracker;
    private readonly Func<string> _status;
    private readonly Func<IReadOnlyList<GameLogNotice>> _notices;
    private readonly Action _changed;
    private readonly Label _header = new() { AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 11), Location = new Point(14, 10) };
    private readonly Label _question = new() { AutoSize = true, ForeColor = Color.FromArgb(255, 206, 112), Location = new Point(16, 38) };
    private readonly DataGridView _contracts = TradeUi.Grid();
    private readonly DataGridView _trades = TradeUi.Grid();
    private readonly ListBox _log = new() { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None };
    private readonly Button _stillActive = TradeUi.Button("Still active");
    private readonly Button _lost = TradeUi.Button("Lost or failed");
    private readonly Button _forget = TradeUi.Button("Remove from list");

    public GameLogForm(GameLogTracker tracker, Func<string> status, Func<IReadOnlyList<GameLogNotice>> notices, Action changed)
    {
        (_tracker, _status, _notices, _changed) = (tracker, status, notices, changed);
        Text = "Freight Planner — Game log";
        Width = 1180;
        Height = 760;
        MinimumSize = new Size(820, 520);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.5f);

        var header = new Panel { Dock = DockStyle.Top, Height = 66, BackColor = TradeUi.Dark };
        header.Controls.AddRange([_header, _question]);

        _contracts.Columns.AddRange(
            TradeUi.Text("Status", 150), TradeUi.Fill("Contract", 220), TradeUi.Fill("Cargo (delivered/total)", 260),
            TradeUi.Number("Reward", 80), TradeUi.Text("Accepted", 100), TradeUi.Text("Last seen", 100));
        _contracts.SelectionChanged += (_, _) => UpdateButtons();
        _trades.Columns.AddRange(
            TradeUi.Text("Time", 100), TradeUi.Text("Side", 50), TradeUi.Text("Commodity", 150), TradeUi.Number("SCU", 60, format: "0.##"),
            TradeUi.Number("aUEC/SCU", 85, format: "N2"), TradeUi.Number("Total", 95), TradeUi.Text("Kiosk", 220), TradeUi.Fill("In Freight Planner", 200));

        _stillActive.Click += (_, _) => Answer(contract => _tracker.ConfirmStillActive(contract.MissionId));
        _lost.Click += (_, _) => Answer(contract => _tracker.MarkEnded(contract.MissionId, LoggedOutcome.Lost, DateTime.UtcNow));
        _forget.Click += (_, _) => Answer(contract => _tracker.Forget(contract.MissionId));
        var close = TradeUi.Button("Close");
        close.Click += (_, _) => Close();

        var contractsBox = new GroupBox { Text = "Contracts the log follows", Dock = DockStyle.Fill, Padding = new Padding(8) };
        contractsBox.Controls.Add(_contracts);
        contractsBox.Controls.Add(TradeUi.Bar(DockStyle.Bottom, _stillActive, _lost, _forget,
            new Label { Text = "A contract the game has not announced since it restarted waits for your answer. The checklist is never changed by it.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(8, 8, 3, 0) }));
        var tradesBox = new GroupBox { Text = "Commodity kiosk trades", Dock = DockStyle.Fill, Padding = new Padding(8) };
        tradesBox.Controls.Add(_trades);
        var logBox = new GroupBox { Text = "What happened", Dock = DockStyle.Fill, Padding = new Padding(8) };
        logBox.Controls.Add(_log);

        var lower = TradeUi.Split(Orientation.Vertical, secondPanel: 380);
        lower.Panel1.Controls.Add(tradesBox);
        lower.Panel2.Controls.Add(logBox);
        var split = TradeUi.Split(Orientation.Horizontal, firstPanel: 300);
        split.Panel1.Controls.Add(contractsBox);
        split.Panel2.Controls.Add(lower);

        Controls.Add(split);
        Controls.Add(TradeUi.Bar(DockStyle.Bottom, close));
        Controls.Add(header);
        RefreshFromLog();
    }

    public void RefreshFromLog()
    {
        if (IsDisposed) return;
        var state = _tracker.State;
        _header.Text = _status();
        var unconfirmed = _tracker.Unconfirmed();
        _question.Text = unconfirmed.Count > 0
            ? $"{unconfirmed.Count} contract(s) not seen since the game restarted. Still active, or lost? Select one and answer below."
            : state.Ship.Length > 0 ? $"Ship: {state.Ship}" + (state.QuantumDestination.Length > 0
                ? state.QuantumArrivedUtc is { } arrived ? $" — quantum arrived {arrived.ToLocalTime():HH:mm}" : $" — quantum to {state.QuantumDestination}"
                : "") : "";

        var selected = (_contracts.CurrentRow?.Tag as LoggedContract)?.MissionId;
        _contracts.Rows.Clear();
        foreach (var contract in state.Contracts.OrderByDescending(x => x.IsActive).ThenByDescending(x => x.LastSeenUtc))
        {
            var waiting = unconfirmed.Contains(contract);
            var index = _contracts.Rows.Add(Status(contract, waiting), contract.Title, contract.Cargo,
                contract.RewardAuec is { } reward ? reward : null, TradeUi.When(contract.AcceptedUtc), TradeUi.When(contract.LastSeenUtc));
            var row = _contracts.Rows[index];
            row.Tag = contract;
            row.DefaultCellStyle.BackColor = waiting ? Color.LemonChiffon : contract.Outcome switch
            {
                LoggedOutcome.Completed => Color.Honeydew,
                LoggedOutcome.Active => Color.White,
                LoggedOutcome.Withdrawn or LoggedOutcome.Gone => Color.WhiteSmoke,
                _ => Color.MistyRose
            };
            if (contract.MissionId == selected) row.Selected = true;
        }

        _trades.Rows.Clear();
        foreach (var trade in state.Trades.OrderByDescending(x => x.Utc))
            _trades.Rows.Add(TradeUi.When(trade.Utc), trade.Buy ? "Buy" : "Sell", trade.Commodity.Length > 0 ? trade.Commodity : "Unknown (" + trade.ResourceGuid[..8] + ")",
                trade.Scu, trade.PricePerScu, trade.Total, trade.ShopLabel, trade.Note.Length > 0 ? trade.Note : "Not part of a trade run");

        _log.BeginUpdate();
        _log.Items.Clear();
        foreach (var notice in _notices().Reverse()) _log.Items.Add($"{notice.Utc.ToLocalTime():HH:mm:ss}  {notice.Text}");
        _log.EndUpdate();
        UpdateButtons();
    }

    private static string Status(LoggedContract contract, bool waiting) => waiting ? "Not seen since restart" : contract.Outcome switch
    {
        LoggedOutcome.Active => "Active",
        LoggedOutcome.Completed => "Completed",
        LoggedOutcome.Failed => "Failed",
        LoggedOutcome.Abandoned => "Abandoned",
        LoggedOutcome.Expired => "Expired",
        LoggedOutcome.Withdrawn => "Withdrawn",
        LoggedOutcome.Lost => "Lost (your answer)",
        _ => "Gone from the game"
    };

    private void UpdateButtons()
    {
        var contract = _contracts.CurrentRow?.Tag as LoggedContract;
        _stillActive.Enabled = _lost.Enabled = contract is { IsActive: true };
        _forget.Enabled = contract is not null;
    }

    private void Answer(Action<LoggedContract> answer)
    {
        if (_contracts.CurrentRow?.Tag is not LoggedContract contract) return;
        answer(contract);
        _changed();
        RefreshFromLog();
    }
}
