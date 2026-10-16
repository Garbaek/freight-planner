using System.Text.Json;

namespace FreightCopilot;

public sealed class LoggedObjective
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public string Commodity { get; set; } = "";
    public string Destination { get; set; } = "";
    public int Delivered { get; set; }
    public int Total { get; set; }
    public bool Completed { get; set; }
    // The cargo for this delivery was collected: its pickup objective is done.
    public bool PickedUp { get; set; }

    public bool IsDelivery => Total > 0;
    public bool IsDone => Completed || IsDelivery && Delivered >= Total;
    // Delivered cargo was picked up too, whatever the log said on the way.
    public bool IsPickedUp => PickedUp || IsDone || Delivered > 0;
}

public sealed class LoggedContract
{
    public string MissionId { get; set; } = "";
    public string Title { get; set; } = "";
    // The first time this mission was seen accepted. A login replay after a restart does not move it.
    public DateTime AcceptedUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    // The game session in which the game last announced this contract. Behind the current session means the
    // contract was active before a restart and has not been announced again since.
    public string SeenInSession { get; set; } = "";
    public List<LoggedObjective> Objectives { get; set; } = [];
    // Pickup objectives the server reported done ("pickup_<id>_0"), kept until their delivery objective is known.
    public List<string> PickupsDone { get; set; } = [];
    public LoggedOutcome Outcome { get; set; }
    public DateTime? EndedUtc { get; set; }
    public int? RewardAuec { get; set; }
    // Set when the player answered the "not seen since the restart" question themself.
    public bool ConfirmedByUser { get; set; }
    // Restarts in a row after which the game did not announce this contract again.
    public int MissedSessions { get; set; }
    // Stored on the community tracker, or refused by it; either way it is not sent again.
    public bool TrackerSubmitted { get; set; }
    public bool TrackerRejected { get; set; }

    public bool IsActive => Outcome == LoggedOutcome.Active;
    public IEnumerable<LoggedObjective> Deliveries => Objectives.Where(x => x.IsDelivery);
    public int TotalScu => Deliveries.Sum(x => x.Total);
    public string Cargo => string.Join(", ", Deliveries.Select(x => $"{x.Delivered}/{x.Total} SCU {x.Commodity} → {x.Destination}"));
}

public sealed class LoggedTrade
{
    public string Fingerprint { get; set; } = "";
    public DateTime Utc { get; set; }
    public bool Buy { get; set; }
    public string Shop { get; set; } = "";
    public string ResourceGuid { get; set; } = "";
    public string Commodity { get; set; } = "";
    public double Scu { get; set; }
    public double Total { get; set; }
    // The trade run this went into, as its start time, and what became of it there.
    public long RunKey { get; set; }
    public string Note { get; set; } = "";

    public double PricePerScu => Scu > 0 ? Total / Scu : 0;
    public string ShopLabel => GameLogParser.ShopLabel(Shop);
}

// Everything the log has said that is still of use, kept in game-log.json beside the app. It holds no player
// name or ID: only missions, cargo, kiosk trades and where reading stopped.
public sealed class GameLogState
{
    public int SchemaVersion { get; set; } = 1;
    public string LogPath { get; set; } = "";
    // The game session the log's events have reached, set when its first line is read.
    public string SessionId { get; set; } = "";
    // Where reading stopped: the file the reader last opened (by its session) and the byte after its last line.
    public string ReaderSessionId { get; set; } = "";
    public long Offset { get; set; }
    public DateTime? SessionStartedUtc { get; set; }
    // The newest line read, in the log's own clock.
    public DateTime? LastLogUtc { get; set; }
    public string Ship { get; set; } = "";
    public string QuantumDestination { get; set; } = "";
    public DateTime? QuantumArrivedUtc { get; set; }
    public List<LoggedContract> Contracts { get; set; } = [];
    public List<LoggedTrade> Trades { get; set; } = [];
}

// One thing worth telling the player, for the status bar and the Game log window.
public sealed record GameLogNotice(DateTime Utc, string Text);

public sealed class GameLogTracker
{
    // After a restart the game announces the active contracts within moments of the player spawning. One that
    // has not been announced this long after the new log started is put to the player as a question.
    public static readonly TimeSpan ReplayWindow = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan AwardWindow = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);
    private const int MaxTrades = 300;

    private readonly string _path;
    private readonly CommodityTable _commodities;

    public GameLogTracker(string appDirectory, CommodityTable commodities)
    {
        _path = Path.Combine(appDirectory, "game-log.json");
        _commodities = commodities;
        State = Load(_path);
    }

    // For tests: no file.
    public GameLogTracker(GameLogState state, CommodityTable commodities)
    {
        _path = "";
        _commodities = commodities;
        State = state;
    }

    public GameLogState State { get; private set; }

    public IReadOnlyList<GameLogNotice> Apply(IEnumerable<GameLogEvent> events)
    {
        var notices = new List<GameLogNotice>();
        foreach (var item in events)
        {
            if (State.LastLogUtc is null || item.Utc > State.LastLogUtc) State.LastLogUtc = item.Utc;
            switch (item)
            {
                case LogSessionStarted session: StartSession(session, notices); break;
                case LogContractAccepted accepted: Accept(accepted, notices); break;
                case LogObjective objective: Objective(objective); break;
                case LogObjectiveDone done: ObjectiveDone(done); break;
                case LogContractEnded ended: End(ended, notices); break;
                case LogAwarded award: Award(award); break;
                case LogCommodityTrade trade: Trade(trade, notices); break;
                case LogQuantum quantum:
                    State.Ship = GameLogParser.ShipLabel(quantum.Ship);
                    if (quantum.Arrived) State.QuantumArrivedUtc = quantum.Utc;
                    else (State.QuantumDestination, State.QuantumArrivedUtc) = (quantum.Destination, null);
                    break;
            }
        }
        Prune();
        return notices;
    }

    // Active contracts the game has not announced again since it restarted. Their fate is the player's to say:
    // they may have failed or expired while the game was down, or the login replay may simply be late.
    public IReadOnlyList<LoggedContract> Unconfirmed() =>
        State.SessionStartedUtc is { } started && State.LastLogUtc is { } now && now - started >= ReplayWindow
            ? State.Contracts.Where(x => x.IsActive && !x.ConfirmedByUser && x.SeenInSession != State.SessionId).ToList()
            : [];

    public void ConfirmStillActive(string missionId)
    {
        if (Find(missionId) is { } contract) contract.ConfirmedByUser = true;
    }

    // The player's own answer for a contract the log lost track of. It never overrides an outcome the game reported.
    public void MarkEnded(string missionId, LoggedOutcome outcome, DateTime utc)
    {
        if (Find(missionId) is not { IsActive: true } contract) return;
        (contract.Outcome, contract.EndedUtc, contract.ConfirmedByUser) = (outcome, utc, true);
    }

    public void Forget(string missionId) => State.Contracts.RemoveAll(x => x.MissionId == missionId);

    public void ResetForNewFile(string path)
    {
        State.LogPath = path;
        State.ReaderSessionId = "";
        State.Offset = 0;
    }

    public void Save()
    {
        if (_path.Length == 0) return;
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(State, JsonDefaults.Options()));
        File.Move(temporary, _path, overwrite: true);
    }

    private static GameLogState Load(string path)
    {
        foreach (var candidate in new[] { path, path + ".tmp" })
        {
            try
            {
                if (File.Exists(candidate) && JsonSerializer.Deserialize<GameLogState>(File.ReadAllText(candidate), JsonDefaults.Options()) is { } state)
                {
                    state.Contracts ??= [];
                    state.Trades ??= [];
                    foreach (var contract in state.Contracts) (contract.Objectives, contract.PickupsDone) = (contract.Objectives ?? [], contract.PickupsDone ?? []);
                    return state;
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return new GameLogState();
    }

    private LoggedContract? Find(string missionId) => State.Contracts.FirstOrDefault(x => x.MissionId.Equals(missionId, StringComparison.OrdinalIgnoreCase));

    private void StartSession(LogSessionStarted session, List<GameLogNotice> notices)
    {
        if (session.SessionId == State.SessionId) return;
        var restarted = State.SessionId.Length > 0;
        // A session that ran long enough for the login replay, and in which an active contract never came up,
        // counts against that contract. Two such sessions in a row and the game no longer has it.
        var replayed = restarted && State.SessionStartedUtc is { } previous && State.LastLogUtc is { } last && last - previous >= ReplayWindow;
        foreach (var contract in State.Contracts.Where(x => x.IsActive && !x.ConfirmedByUser && x.SeenInSession != State.SessionId))
        {
            if (!replayed || ++contract.MissedSessions < 2) continue;
            (contract.Outcome, contract.EndedUtc) = (LoggedOutcome.Gone, session.Utc);
            notices.Add(new(session.Utc, $"No longer listed by the game after two restarts: {contract.Title}"));
        }
        State.SessionId = session.SessionId;
        State.SessionStartedUtc = session.Utc;
        State.QuantumDestination = "";
        State.QuantumArrivedUtc = null;
        foreach (var contract in State.Contracts.Where(x => x.IsActive)) contract.ConfirmedByUser = false;
        var active = State.Contracts.Count(x => x.IsActive);
        if (restarted)
            notices.Add(new(session.Utc, active > 0
                ? $"The game restarted. Waiting for it to announce {active} active contract(s) again."
                : "The game restarted."));
    }

    private void Accept(LogContractAccepted accepted, List<GameLogNotice> notices)
    {
        var contract = Find(accepted.MissionId);
        if (contract is null)
        {
            State.Contracts.Add(new LoggedContract
            {
                MissionId = accepted.MissionId, Title = accepted.Title, AcceptedUtc = accepted.Utc,
                LastSeenUtc = accepted.Utc, SeenInSession = State.SessionId
            });
            notices.Add(new(accepted.Utc, $"Contract accepted: {accepted.Title}"));
            return;
        }
        // The login replay of a contract already known: the same mission resumed, never a second contract.
        var resumed = contract.SeenInSession != State.SessionId;
        contract.LastSeenUtc = accepted.Utc;
        contract.SeenInSession = State.SessionId;
        contract.MissedSessions = 0;
        // A contract given up on too early was only late; the game knows best.
        if (contract.Outcome is LoggedOutcome.Gone or LoggedOutcome.Lost) (contract.Outcome, contract.EndedUtc) = (LoggedOutcome.Active, null);
        if (contract.Title.Length == 0) contract.Title = accepted.Title;
        if (resumed && contract.IsActive) notices.Add(new(accepted.Utc, $"Contract picked up again after the restart: {contract.Title}"));
    }

    private void Objective(LogObjective objective)
    {
        var contract = Find(objective.MissionId);
        if (contract is null)
        {
            // An objective without its acceptance: the log was started part-way, or the acceptance line changed.
            contract = new LoggedContract { MissionId = objective.MissionId, AcceptedUtc = objective.Utc, SeenInSession = State.SessionId };
            State.Contracts.Add(contract);
        }
        contract.LastSeenUtc = objective.Utc;
        contract.SeenInSession = State.SessionId;
        contract.MissedSessions = 0;
        var delivery = objective.Delivery;
        // Objective IDs are stable across the login replay; text is the fallback when a line has none.
        var known = contract.Objectives.FirstOrDefault(x => objective.ObjectiveId.Length > 0 && x.Id == objective.ObjectiveId)
                    ?? contract.Objectives.FirstOrDefault(x => delivery is not null && x.IsDelivery &&
                           x.Commodity.Equals(delivery.Commodity, StringComparison.OrdinalIgnoreCase) &&
                           x.Destination.Equals(delivery.Destination, StringComparison.OrdinalIgnoreCase) && x.Total == delivery.Total)
                    ?? contract.Objectives.FirstOrDefault(x => delivery is null && x.Text.Equals(objective.Text, StringComparison.OrdinalIgnoreCase));
        if (known is null)
        {
            known = new LoggedObjective { Id = objective.ObjectiveId, Text = objective.Text };
            contract.Objectives.Add(known);
        }
        if (delivery is not null)
        {
            (known.Commodity, known.Destination, known.Total) = (delivery.Commodity, delivery.Destination, delivery.Total);
            // Progress only moves forward: the replay after a restart says 0/7 even when 4 were delivered.
            known.Delivered = Math.Max(known.Delivered, Math.Min(delivery.Delivered, delivery.Total));
        }
        if (objective.Completed)
        {
            known.Completed = true;
            if (known.IsDelivery) known.Delivered = known.Total;
        }
        if (Pairs(known.Id) is { } pair && contract.PickupsDone.Contains(pair)) known.PickedUp = true;
    }

    private void ObjectiveDone(LogObjectiveDone done)
    {
        if (Find(done.MissionId) is not { } contract) return;
        contract.LastSeenUtc = done.Utc;
        var id = done.ObjectiveId;
        if (id.StartsWith("pickup_", StringComparison.OrdinalIgnoreCase))
        {
            var pair = id["pickup_".Length..];
            if (!contract.PickupsDone.Contains(pair)) contract.PickupsDone.Add(pair);
            foreach (var objective in contract.Objectives.Where(x => Pairs(x.Id) == pair)) objective.PickedUp = true;
        }
        else if (contract.Objectives.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } objective)
        {
            objective.Completed = true;
            if (objective.IsDelivery) objective.Delivered = objective.Total;
        }
    }

    // "dropoff_1f93…_0" belongs with "pickup_1f93…_0": the same cargo, collected and delivered.
    private static string? Pairs(string objectiveId) =>
        objectiveId.StartsWith("dropoff_", StringComparison.OrdinalIgnoreCase) ? objectiveId["dropoff_".Length..] : null;

    private void End(LogContractEnded ended, List<GameLogNotice> notices)
    {
        var contract = Find(ended.MissionId);
        if (contract is null)
        {
            if (ended.Title.Length == 0) return;
            contract = new LoggedContract { MissionId = ended.MissionId, Title = ended.Title, AcceptedUtc = ended.Utc, LastSeenUtc = ended.Utc, SeenInSession = State.SessionId };
            State.Contracts.Add(contract);
        }
        if (contract.Title.Length == 0) contract.Title = ended.Title;
        contract.LastSeenUtc = ended.Utc;
        // The first outcome the game reports stands; the notice and the two server lines that follow repeat it.
        // Only a guess (the player's "lost", or "gone" after restarts) gives way to what the game later says.
        if (!contract.IsActive && contract.Outcome is not (LoggedOutcome.Lost or LoggedOutcome.Gone)) return;
        contract.Outcome = ended.Outcome;
        contract.EndedUtc = ended.Utc;
        if (ended.Outcome == LoggedOutcome.Completed)
            foreach (var objective in contract.Objectives) { objective.Completed = true; if (objective.IsDelivery) objective.Delivered = objective.Total; }
        notices.Add(new(ended.Utc, ended.Outcome switch
        {
            LoggedOutcome.Completed => $"Contract complete: {contract.Title}",
            LoggedOutcome.Failed => $"Contract failed: {contract.Title}",
            LoggedOutcome.Abandoned => $"Contract abandoned: {contract.Title}",
            LoggedOutcome.Expired => $"Contract expired: {contract.Title}",
            _ => $"Contract withdrawn: {contract.Title}"
        }));
    }

    // Completed hauling contracts the community tracker does not have yet. One is ready once its award has been
    // read, or once the log has moved past the time an award would have followed.
    public IReadOnlyList<LoggedContract> ForCommunityTracker() =>
        State.Contracts.Where(x => x.Outcome == LoggedOutcome.Completed && !x.TrackerSubmitted && !x.TrackerRejected &&
                                   x.TotalScu > 0 && x.EndedUtc is { } ended && Guid.TryParse(x.MissionId, out _) &&
                                   (x.RewardAuec is not null || State.LastLogUtc is { } last && last - ended > AwardWindow))
            .ToList();

    private void Award(LogAwarded award)
    {
        // Several contracts handed in together are followed by their awards in the same order.
        var paid = State.Contracts
            .Where(x => x.Outcome == LoggedOutcome.Completed && x.RewardAuec is null && x.EndedUtc is { } ended &&
                        ended <= award.Utc && award.Utc - ended <= AwardWindow)
            .OrderBy(x => x.EndedUtc).FirstOrDefault();
        if (paid is not null) paid.RewardAuec = award.Auec;
    }

    private void Trade(LogCommodityTrade trade, List<GameLogNotice> notices)
    {
        if (State.Trades.Any(x => x.Fingerprint == trade.Fingerprint)) return;
        var name = _commodities.Name(trade.ResourceGuid) ?? "";
        State.Trades.Add(new LoggedTrade
        {
            Fingerprint = trade.Fingerprint, Utc = trade.Utc, Buy = trade.Buy, Shop = trade.Shop, ResourceGuid = trade.ResourceGuid,
            Commodity = name, Scu = trade.Scu, Total = trade.Total
        });
        notices.Add(new(trade.Utc, $"{(trade.Buy ? "Bought" : "Sold")} {trade.Scu:0.##} SCU {(name.Length > 0 ? name : "of an unknown commodity")} " +
                                   $"for {trade.Total:N0} aUEC at {GameLogParser.ShopLabel(trade.Shop)}"));
    }

    private void Prune()
    {
        if (State.LastLogUtc is not { } now) return;
        State.Contracts.RemoveAll(x => !x.IsActive && now - (x.EndedUtc ?? x.LastSeenUtc) > KeepFor);
        State.Trades.RemoveAll(x => now - x.Utc > KeepFor);
        if (State.Trades.Count > MaxTrades) State.Trades.RemoveRange(0, State.Trades.Count - MaxTrades);
    }
}
