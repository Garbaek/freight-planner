namespace FreightCopilot;

// Turns what the log saw into checklist ticks and journal amounts. The rules that keep a restart harmless:
// a contract is matched to a planned one by its cargo and then held by mission ID, ticks only ever add (a tick
// the player removes is not put back), and nothing here is decided by where the ship is.
public static class GameLogApplier
{
    public sealed record Tick(string Key, int LoadedScu);

    public sealed record RunPurchase(int Scu, double PricePerScu, DateTime Utc, IReadOnlyList<LoggedTrade> Trades);

    // Buys made in several goes (the kiosk sells one box size at a time) are one purchase once the player stops.
    public static readonly TimeSpan PurchaseSettle = TimeSpan.FromSeconds(30);
    // A screenshot of the offer is taken before the contract is accepted, never long after.
    private static readonly TimeSpan CaptureSlack = TimeSpan.FromMinutes(10);

    // The checklist rows the log has shown to be done that it has not ticked before. scans are the contracts of
    // the checklist being flown, which may no longer be the current plan: an accepted contract's offer timer runs
    // out long before it is delivered. New mission bindings are written into progress.
    public static IReadOnlyList<Tick> ExecutionTicks(IEnumerable<ContractScan> scans, ExecutionProgress progress, IReadOnlyList<LoggedContract> contracts)
    {
        var ticks = new List<Tick>();
        var bound = progress.LogMissions.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var scan in scans.OrderBy(x => x.CapturedAtUtc))
        {
            var fp = ContractIdentity.Fingerprint(scan);
            LoggedContract? logged = null;
            int[]? legs = null;
            if (progress.LogMissions.TryGetValue(fp, out var missionId))
            {
                logged = contracts.FirstOrDefault(x => x.MissionId.Equals(missionId, StringComparison.OrdinalIgnoreCase));
                if (logged is not null) legs = MatchLegs(scan, logged);
            }
            else
            {
                (logged, legs) = contracts
                    .Where(x => !bound.Contains(x.MissionId) && (scan.CapturedAtUtc == default || x.AcceptedUtc >= scan.CapturedAtUtc - CaptureSlack))
                    .Select(x => (Contract: x, Legs: MatchLegs(scan, x)))
                    .Where(x => x.Legs is not null)
                    .OrderBy(x => x.Contract.AcceptedUtc)
                    .Select(x => ((LoggedContract?)x.Contract, x.Legs))
                    .FirstOrDefault();
                if (logged is null) continue;
                progress.LogMissions[fp] = logged.MissionId;
                bound.Add(logged.MissionId);
            }
            if (logged is null || legs is null) continue;

            ticks.Add(new($"accept|{fp}", 0));
            var deliveries = logged.Deliveries.ToList();
            for (var objective = 0; objective < deliveries.Count; objective++)
            {
                var delivered = deliveries[objective].IsDone || logged.Outcome == LoggedOutcome.Completed;
                if (!delivered && !deliveries[objective].IsPickedUp) continue;
                var leg = legs[objective];
                var identity = $"{fp}|{leg}";
                // The pickup objective completes once all of the leg's cargo is out of the freight elevator and
                // on board, so it ticks collecting and loading with the full SCU.
                ticks.Add(new($"collect|{identity}", 0));
                ticks.Add(new($"load|{identity}", scan.Cargo[leg].Scu));
                if (!delivered) continue;
                ticks.Add(new($"unload|{identity}", 0));
                ticks.Add(new($"deliver|{identity}", 0));
            }
        }
        return ticks.Where(x => !progress.LogApplied.Contains(x.Key)).ToList();
    }

    // Which cargo leg of the planned contract each delivery objective of the logged one is, or null when the two
    // are not the same contract: every leg must be one objective with the same commodity, SCU and destination.
    public static int[]? MatchLegs(ContractScan scan, LoggedContract logged)
    {
        var deliveries = logged.Deliveries.ToList();
        if (deliveries.Count == 0 || deliveries.Count != scan.Cargo.Count) return null;
        var used = new bool[scan.Cargo.Count];
        var result = new int[deliveries.Count];
        for (var i = 0; i < deliveries.Count; i++)
        {
            var objective = deliveries[i];
            var leg = Enumerable.Range(0, scan.Cargo.Count).FirstOrDefault(j => !used[j] && scan.Cargo[j].Scu == objective.Total &&
                SameName(scan.Cargo[j].Commodity, objective.Commodity) && SamePlace(scan.Cargo[j].Destination, objective.Destination), -1);
            if (leg < 0) return null;
            used[leg] = true;
            result[i] = leg;
        }
        return result;
    }

    // The trade run's purchase as the kiosk recorded it, once the buying has settled. Null when there is nothing
    // new to record: no matching buy yet, still buying, or a sale already fixed the purchase.
    public static RunPurchase? Purchase(TradeRun run, IEnumerable<LoggedTrade> trades, DateTime nowUtc)
    {
        if (run.Sales.Count > 0) return null;
        var buys = trades.Where(x => x.Buy && x.Utc >= run.StartedUtc && SameName(x.Commodity, run.Commodity)).OrderBy(x => x.Utc).ToList();
        // Buys after the first sale of this cargo belong to the next lot, not this one.
        var firstSale = trades.Where(x => !x.Buy && x.Utc >= run.StartedUtc && SameName(x.Commodity, run.Commodity)).Select(x => (DateTime?)x.Utc).Min();
        if (firstSale is { } cutoff) buys = buys.Where(x => x.Utc < cutoff).ToList();
        if (buys.Count == 0 || nowUtc - buys[^1].Utc < PurchaseSettle && firstSale is null) return null;
        var scu = buys.Sum(x => x.Scu);
        var whole = (int)Math.Round(scu);
        if (whole <= 0) return null;
        return new RunPurchase(whole, buys.Sum(x => x.Total) / scu, buys[^1].Utc, buys);
    }

    // Sales of the run's cargo that the run does not have yet, oldest first.
    public static IReadOnlyList<LoggedTrade> NewSales(TradeRun run, IEnumerable<LoggedTrade> trades) =>
        trades.Where(x => !x.Buy && x.Utc >= run.StartedUtc && SameName(x.Commodity, run.Commodity) &&
                          !run.Sales.Any(sale => sale.SoldUtc == DateTime.SpecifyKind(x.Utc, DateTimeKind.Utc)))
            .OrderBy(x => x.Utc).ToList();

    // The run's buyer the kiosk most likely was, judged by the place names in the shop's name. The planned
    // destination when nothing in the name points elsewhere.
    public static TradeSaleOption SaleOption(TradeRun run, string shop)
    {
        var words = Words(GameLogParser.ShopLabel(shop));
        var ranked = run.SaleOptions
            .Select(x => (Option: x, Score: Words($"{x.TerminalName} {x.Detail}").Count(words.Contains)))
            .OrderByDescending(x => x.Score).ToList();
        var planned = run.SaleOptions.FirstOrDefault(x => x.TerminalId == run.DestinationId) ?? run.SaleOptions[0];
        return ranked.Count > 0 && ranked[0].Score > 0 && (ranked.Count == 1 || ranked[0].Score > ranked[1].Score) ? ranked[0].Option : planned;
    }

    public static bool SameName(string a, string b)
    {
        var (x, y) = (Squash(a), Squash(b));
        if (x.Length == 0 || y.Length == 0) return false;
        return x == y || Math.Min(x.Length, y.Length) >= 5 && (x.Contains(y) || y.Contains(x)) || NameMatcher.Score(x, y) >= 0.85;
    }

    // The contract screen and the log name the same place differently: "Ambitious Dream Station at Crusader's LI
    // Lagrange point" against "CRU-L1 Ambitious Dream Station", "NB Int. Spaceport on microTech" against
    // "NB Int. Spaceport". With the code in front and the "at …"/"on …" tail off, one name's words are all in the other's.
    public static bool SamePlace(string a, string b)
    {
        if (SameName(ManifestOptimizer.NormalizeLocation(a), ManifestOptimizer.NormalizeLocation(b))) return true;
        var (x, y) = (PlaceWords(a), PlaceWords(b));
        if (x.Count == 0 || y.Count == 0) return false;
        var (small, large) = x.Count <= y.Count ? (x, y) : (y, x);
        return small.All(word => large.Any(other => other == word || word.Length >= 5 && NameMatcher.Score(word, other) >= 0.8));
    }

    private static readonly HashSet<string> PlaceFiller = new(StringComparer.OrdinalIgnoreCase) { "THE", "OF", "AND", "STATION" };

    private static List<string> PlaceWords(string place)
    {
        var core = System.Text.RegularExpressions.Regex.Replace(place, @"\s+(?:at|on|in|above|orbiting)\s+.*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        core = System.Text.RegularExpressions.Regex.Replace(core, @"^\s*[A-Z]{3}-L\d\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return System.Text.RegularExpressions.Regex.Split(core.ToUpperInvariant(), "[^A-Z0-9]+")
            .Where(x => x.Length >= 2 && !PlaceFiller.Contains(x)).ToList();
    }

    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
        { "SHOP", "ADMIN", "OFFICE", "CARGO", "COMMODITIES", "COMMODITY", "TERMINAL", "STATION", "TRADE", "CENTER", "MARKET", "SOCIAL", "BASE" };

    private static HashSet<string> Words(string text) =>
        text.Split([' ', '-', '_', '(', ')', ',', '.', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.ToUpperInvariant()).Where(x => x.Length >= 4 && !Generic.Contains(x)).ToHashSet();

    private static string Squash(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
