namespace FreightCopilot;

// "I am here with this cargo, where do I sell it?" for goods the player already carries, such as a mission reward.
public sealed class SellCargoPanel : UserControl
{
    private const int TerminalColumn = 0, PriceColumn = 3;

    private readonly TradeContext _context;
    private readonly Func<string> _station;
    private readonly DataGridView _grid = TradeUi.Grid();
    private readonly ComboBox _location = Picker(320);
    private readonly ComboBox _commodity = Picker(220);
    private readonly NumericUpDown _scu = new() { Minimum = 1, Maximum = 100_000, Value = 1, Width = 80, Margin = new Padding(3, 3, 10, 0) };
    private readonly CheckBox _otherSystems = new() { Text = "Include other star systems", AutoSize = true, Margin = new Padding(3, 6, 12, 0) };
    private readonly ComboBox _ranking = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Margin = new Padding(3, 3, 12, 0) };
    private readonly Label _status = TradeUi.Caption("Loading stations from UEX…");
    private Dictionary<int, double> _distances = [];
    private int _distancesFor, _request;

    public SellCargoPanel(TradeContext context, Func<string> station)
    {
        _context = context;
        _station = station;
        Dock = DockStyle.Fill;
        _grid.Columns.Add(TradeUi.Fill("Sell at", 220));
        _grid.Columns.Add(TradeUi.Text("Where", 150));
        _grid.Columns.Add(TradeUi.Number("Dist. (Gm)", 80, "Quantum travel distance in gigametres from where you are, from UEX's routes out of it; empty when UEX has none."));
        _grid.Columns.Add(TradeUi.Number("Price / SCU", 88, format: "#,0.##"));
        _grid.Columns.Add(TradeUi.Number("Demand SCU", 86, "How much the terminal last reported it takes; empty when there is no figure."));
        _grid.Columns.Add(TradeUi.Number("Sells SCU", 74, "Your cargo, limited by the reported demand."));
        _grid.Columns.Add(TradeUi.Number("Brings", 96, "Sells SCU multiplied by the price."));
        _grid.Columns.Add(TradeUi.Number("vs. here", 96, "What selling here instead of where you are earns more or less."));
        _grid.Columns.Add(TradeUi.Text("Age", 64, "Since the price was reported to UEX or seen by you."));
        _grid.Columns.Add(TradeUi.Text("Source", 110));
        _grid.Columns.Add(TradeUi.Text("Confidence", 84, "High: your own price from the last 12 hours. Medium: your own within the trusted period, or a UEX report from the last day. Low: a UEX report up to a week old. Stale: older than that."));
        _ranking.Items.AddRange(["Most money", "Nearest first"]);
        _ranking.SelectedIndex = 0;

        Controls.Add(_grid);
        Controls.Add(TradeUi.Bar(DockStyle.Bottom, _otherSystems, TradeUi.Caption("Rank"), _ranking, _status));
        Controls.Add(TradeUi.Bar(DockStyle.Top, TradeUi.Caption("I am at"), _location, TradeUi.Caption("I want to sell"), _scu, TradeUi.Caption("SCU of"), _commodity));

        _location.SelectedIndexChanged += async (_, _) => await ShowAsync();
        _commodity.SelectedIndexChanged += async (_, _) => await ShowAsync();
        _scu.ValueChanged += async (_, _) => await ShowAsync();
        _otherSystems.CheckedChanged += async (_, _) => await ShowAsync();
        _ranking.SelectedIndexChanged += async (_, _) => await ShowAsync();
        _context.Changed += OnContextChanged;
        Disposed += (_, _) => _context.Changed -= OnContextChanged;
    }

    private static ComboBox Picker(int width) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDown, Width = width, Margin = new Padding(3, 3, 10, 0), IntegralHeight = false, DropDownHeight = 420,
        AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems
    };

    private UexTerminal? Here => _location.SelectedItem as UexTerminal;
    private UexCommodity? Commodity => _commodity.SelectedItem as UexCommodity;

    private async void OnContextChanged()
    {
        if (_location.Items.Count == 0 && _context.Terminals.Count > 0)
        {
            var station = _station();
            TradeUi.Fill(_location, _context.Terminals, x => x.ToString() == station);
            TradeUi.Fill(_commodity, _context.Commodities);
            _status.Text = "Pick where you are, how much you carry and what it is.";
        }
        await ShowAsync();
    }

    private async Task ShowAsync()
    {
        if (Here is not { } here || Commodity is not { } commodity)
        {
            _grid.Rows.Clear();
            return;
        }
        var request = ++_request;
        // UEX's routes out of the location are the only distances it publishes; without them the list still works.
        string? noDistances = null;
        if (_distancesFor != here.Id)
        {
            _status.Text = $"Asking UEX for distances from {here.Label}…";
            try
            {
                var routes = await _context.Uex.RoutesFromAsync(here.Id, CancellationToken.None);
                if (request != _request) return;
                _distances = SellFinder.Distances(routes.Rows);
            }
            catch (UexException ex)
            {
                if (request != _request) return;
                _distances = [];
                noDistances = $" Distances are missing: {ex.Message}";
            }
            _distancesFor = here.Id;
        }

        var now = DateTime.UtcNow;
        var mode = _context.Settings.PriceMode;
        List<MarketObservation> seen = [];
        string? problem = null;
        if (mode != PriceMode.UexOnly && _context.HasStore)
        {
            try { seen = _context.Store.Observations(); }
            catch (Microsoft.Data.Sqlite.SqliteException ex) { problem = $" Your own prices could not be read ({ex.Message}), so these are UEX's alone."; }
        }
        if (!_context.HasStore) mode = PriceMode.UexOnly;
        var scu = (int)_scu.Value;
        var (options, elsewhere) = SellFinder.Find(here, commodity.Id, scu, _context.Terminals, _otherSystems.Checked, mode, new LocalPrices(seen),
            _context.Price, _distances, now, TimeSpan.FromHours(_context.Settings.LocalPriceMaxAgeHours));
        if (_ranking.SelectedIndex == 1) options = options.OrderBy(x => x.Distance ?? double.MaxValue).ThenByDescending(x => x.Revenue).ToList();
        var atHere = options.FirstOrDefault(x => x.IsHere);

        _grid.Rows.Clear();
        foreach (var option in options)
        {
            var terminal = option.Terminal;
            var where = option.IsHere ? "You are here"
                : terminal.StarSystemName == here.StarSystemName && !string.IsNullOrWhiteSpace(terminal.PlanetName) && terminal.PlanetName == here.PlanetName
                    ? $"{terminal.PlanetName} (same as you)" : terminal.Region;
            var row = _grid.Rows[_grid.Rows.Add(terminal.Label, where, option.Distance, option.Sell.Price, option.Sell.Scu is > 0 ? option.Sell.Scu : null,
                (double)option.SellableScu, option.Revenue, atHere is null || option.IsHere ? null : option.Revenue - atHere.Revenue,
                TradeUi.Age(option.Sell.AsOfUtc, now), TradeUi.Source(option.Sell.Source), PriceSelector.Rate(option.Sell, now).ToString())];
            row.Tag = option;
            if (terminal.FullName.Length > 0) row.Cells[TerminalColumn].ToolTipText = terminal.FullName;
            if (option.Sell.IsLocal) row.Cells[PriceColumn].Style.BackColor = TradeUi.Mine;
            if (option.IsHere) row.DefaultCellStyle.Font = new Font(_grid.Font, FontStyle.Bold);
            if (option.SellableScu < scu) row.Cells[5].Style.ForeColor = Color.Firebrick;
            if (atHere is not null && !option.IsHere) row.Cells[7].Style.ForeColor = option.Revenue >= atHere.Revenue ? Color.FromArgb(23, 128, 93) : Color.Firebrick;
        }
        _grid.ClearSelection();

        var hidden = elsewhere > 0 ? $" {elsewhere:N0} more buy it in another star system." : "";
        var best = options.MaxBy(x => x.Revenue);
        _status.Text = options.Count == 0
            ? $"{(mode == PriceMode.LocalOnly ? "You have" : "UEX has")} no terminal that buys {commodity.Name}{(_otherSystems.Checked ? "" : $" in {here.StarSystemName}")}.{hidden}"
            : (atHere is null ? $"{here.Label} does not buy {commodity.Name}, as far as {(mode == PriceMode.LocalOnly ? "you have seen" : "UEX knows")}. "
                  : $"Here: {atHere.Revenue:N0} aUEC for {atHere.SellableScu:N0} SCU. ") +
              (best is not null && best != atHere ? $"Best: {best.Terminal.Label}, {best.Revenue:N0} aUEC" +
                  (atHere is null ? "." : $" ({best.Revenue - atHere.Revenue:+#,0;-#,0} against selling here).") : "Nowhere pays more than here.") + hidden;
        _status.Text += noDistances + problem;
    }
}
