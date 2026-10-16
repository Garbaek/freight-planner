using System.Text;

namespace FreightCopilot.Tests;

// Lines below are shaped exactly like the game's Game.log (build 4.10), with the player's name and IDs replaced.
public sealed class GameLogTests
{
    private const string MissionA = "fde4a0c7-80a7-40e0-b0b8-dc2ccd8915c3";
    private const string MissionB = "382a0cd5-2fdb-4f20-a96a-d62400cc9b99";
    private const string Compboard = "9177e3bb-6714-49f5-8beb-46a981226ff6";

    private static string At(DateTime utc) => $"<{utc:yyyy-MM-ddTHH:mm:ss.fff}Z>";
    private static readonly DateTime T0 = new(2026, 9, 15, 6, 50, 0, DateTimeKind.Utc);

    private static string SessionLine(DateTime utc, string id) => $"{At(utc)} [Trace] @session:      '{id}'";

    private static string Accepted(DateTime utc, string mission, string title = "Rookie Rank - Direct Extra Small Cargo Haul") =>
        $"{At(utc)} [Notice] <SHUDEvent_OnNotification> Added notification \"Contract Accepted:  {title}: \" [17] to queue. New queue size: 1, MissionId: [{mission}], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]";

    private static string Objective(DateTime utc, string mission, string text, string objective = "dropoff_beced908-de75-4e35-ad4c-e95434ff33b3_0") =>
        $"{At(utc)} [Notice] <SHUDEvent_OnNotification> Added notification \"New Objective: {text}: \" [18] to queue. New queue size: 2, MissionId: [{mission}], ObjectiveId: [{objective}] [Team_CoreGameplayFeatures][Missions][Comms]";

    private static string Complete(DateTime utc, string mission, string title = "Rookie Rank - Direct Extra Small Cargo Haul") =>
        $"{At(utc)} [Notice] <SHUDEvent_OnNotification> Added notification \"Contract Complete: {title}: \" [27] to queue. New queue size: 1, MissionId: [{mission}], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]";

    private static string Awarded(DateTime utc, int auec) =>
        $"{At(utc)} [Notice] <SHUDEvent_OnNotification> Added notification \"Awarded {auec} aUEC: \" [28] to queue. New queue size: 1, MissionId: [00000000-0000-0000-0000-000000000000], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]";

    // The game writes numbers the invariant way whatever this PC's region is.
    private static string Buy(DateTime utc, double total, int centiScu, string guid = Compboard) => FormattableString.Invariant(
        $"{At(utc)} [Notice] <CEntityComponentCommodityUIProvider::SendCommodityBuyRequest> Sending SShopCommodityBuyRequest - playerId[100] shopId[862550914444] shopName[SCShop_AdminOffice_Nyx_SocialStation] kioskId[862550914443] price[{total:0.000000}] shopPricePerCentiSCU[281.137512] resourceGUID[{guid}] autoLoading[1] quantity[{centiScu:0.000000} cSCU] Cargo Box Data: boxSize[1.000000] | unitAmount[6] [Team_CoreGameplayFeatures][Shops][UI]");

    private static string Sell(DateTime utc, double total, int scu, string guid = Compboard) => FormattableString.Invariant(
        $"{At(utc)} [Notice] <CEntityComponentCommodityUIProvider::SendCommoditySellRequest> Sending SShopCommoditySellRequest - playerId[100] shopId[862549637592] shopName[SCShop_Levski_CargoOffice_Commodities] kioskId[862549637591] amount[{total:0.000000}] resourceGUID[{guid}] autoLoading[0] quantity[{scu}] transactionMode[Location] Cargo Box Data:  [boxSize[1] | unitAmount[6]] [Team_CoreGameplayFeatures][Shops][UI]");

    private static List<GameLogEvent> Parse(params string[] lines)
    {
        var parser = new GameLogParser();
        return lines.Select(parser.Feed).OfType<GameLogEvent>().ToList();
    }

    private static GameLogTracker Tracker() => new(new GameLogState(), CommodityTable.From(new Dictionary<string, string> { [Compboard] = "Compboard" }));

    [Fact]
    public void ReadsContractObjectivesAwardsAndTrades()
    {
        var events = Parse(
            SessionLine(T0, "F7AC062D-B5A4-C340-AF63-3DEC40B1758F"),
            Accepted(T0, MissionA),
            Objective(T0, MissionA, "Deliver 0/7 SCU of Carbon to Baijini Point"),
            $"{At(T0)}    \"New Objective: Deliver 0/7 SCU of Carbon to Baijini Point: \" [18]",
            Complete(T0.AddMinutes(20), MissionA),
            Awarded(T0.AddMinutes(20), 45500),
            $"{At(T0.AddMinutes(20))} [Notice] <MissionEnded> Received MissionEnded push message for: mission_id {MissionA} - mission_state MISSION_STATE_COMPLETED [Team_GameServices][Missions]",
            $"{At(T0.AddMinutes(20))} [Notice] <EndMission> Ending mission for player. MissionId[{MissionA}] Player[Pilot] PlayerId[100] CompletionType[Abandon] Reason[Mission Ended] [Team_MissionFeatures][Missions]",
            Buy(T0.AddMinutes(30), 168683, 600),
            Sell(T0.AddMinutes(60), 207900, 6),
            $"{At(T0)} [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][13000] | NOT AUTH | CNOU_Nomad_Teach_881457494586[881457494586]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|Player has selected point rs_ext_pyro2_l4 as their destination, routing locally [Team_CGP4][QuantumTravel]");

        Assert.Equal("f7ac062d-b5a4-c340-af63-3dec40b1758f", Assert.IsType<LogSessionStarted>(events[0]).SessionId);
        Assert.Equal("Rookie Rank - Direct Extra Small Cargo Haul", Assert.IsType<LogContractAccepted>(events[1]).Title);
        var delivery = Assert.IsType<LogObjective>(events[2]).Delivery!;
        Assert.Equal((0, 7, "Carbon", "Baijini Point"), (delivery.Delivered, delivery.Total, delivery.Commodity, delivery.Destination));
        // The indented queue dump that follows each notice is not a second notice.
        Assert.Equal(LoggedOutcome.Completed, Assert.IsType<LogContractEnded>(events[3]).Outcome);
        Assert.Equal(45500, Assert.IsType<LogAwarded>(events[4]).Auec);
        Assert.Equal(LoggedOutcome.Completed, Assert.IsType<LogContractEnded>(events[5]).Outcome);
        Assert.Equal(LoggedOutcome.Abandoned, Assert.IsType<LogContractEnded>(events[6]).Outcome);
        var buy = Assert.IsType<LogCommodityTrade>(events[7]);
        Assert.True(buy.Buy);
        Assert.Equal(6, buy.Scu, 3);
        Assert.Equal(28113.83, buy.PricePerScu, 2);
        var sell = Assert.IsType<LogCommodityTrade>(events[8]);
        Assert.Equal((false, 6.0, 34650.0), (sell.Buy, sell.Scu, sell.PricePerScu));
        Assert.Equal("Levski Cargo Office Commodities", GameLogParser.ShopLabel(sell.Shop));
        var quantum = Assert.IsType<LogQuantum>(events[9]);
        Assert.Equal(("CNOU_Nomad_Teach", "rs_ext_pyro2_l4", false), (quantum.Ship, quantum.Destination, quantum.Arrived));
    }

    [Fact]
    public void JoinsANotificationThatRunsOverTwoLines()
    {
        var events = Parse(
            $"{At(T0)} [Notice] <SHUDEvent_OnNotification> Added notification \"Objective Complete: Go to Hurston Cave",
            $"{At(T0)} : \" [18] to queue. New queue size: 1, MissionId: [{MissionA}], ObjectiveId: [9be5ab60-ebf1-0c4b-85db-c9c67718dfb4] [Team_CoreGameplayFeatures][Missions][Comms]",
            Accepted(T0, MissionB));

        var objective = Assert.IsType<LogObjective>(events[0]);
        Assert.True(objective.Completed);
        Assert.Equal("Go to Hurston Cave", objective.Text);
        Assert.IsType<LogContractAccepted>(events[1]);
    }

    [Fact]
    public void ReaderLeavesAHalfWrittenLineAndStartsOverOnANewGameSession()
    {
        var folder = Directory.CreateTempSubdirectory("freightplanner-gamelog-").FullName;
        try
        {
            var path = Path.Combine(folder, "Game.log");
            File.WriteAllText(path, SessionLine(T0, "aaaaaaaa-0000-0000-0000-000000000001") + "\r\n" + Accepted(T0, MissionA) + "\r\n" + "<2026-09-15T06:51:00.000Z> partial", new UTF8Encoding(false));
            var reader = new GameLogReader(path);
            Assert.Equal(2, reader.ReadNew().Count);
            Assert.Empty(reader.ReadNew());
            File.AppendAllText(path, " line\r\n");
            Assert.Equal("<2026-09-15T06:51:00.000Z> partial line", Assert.Single(reader.ReadNew()));

            // The game restarted: a new file at the same path, larger than where reading had stopped.
            var restarted = new StringBuilder(SessionLine(T0.AddHours(1), "bbbbbbbb-0000-0000-0000-000000000002") + "\r\n");
            for (var i = 0; i < 50; i++) restarted.Append(Accepted(T0.AddHours(1), MissionA)).Append("\r\n");
            File.WriteAllText(path, restarted.ToString(), new UTF8Encoding(false));
            var lines = reader.ReadNew();
            Assert.Equal(51, lines.Count);
            Assert.Contains("bbbbbbbb", lines[0]);

            // Resumed after Freight Planner itself restarted: nothing is read twice.
            var resumed = new GameLogReader(path);
            resumed.Resume(reader.SessionId, reader.Offset);
            Assert.Empty(resumed.ReadNew());
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void TheLoginReplayAfterACrashResumesTheContractAndNeverMovesProgressBack()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(
            SessionLine(T0, "aaaaaaaa-0000-0000-0000-000000000001"),
            Accepted(T0, MissionA),
            Objective(T0.AddMinutes(1), MissionA, "Deliver 4/7 SCU of Carbon to Baijini Point")));

        // Crash in quantum; the new log replays the contract as if it were new, at 0/7.
        var notices = tracker.Apply(Parse(
            SessionLine(T0.AddMinutes(30), "bbbbbbbb-0000-0000-0000-000000000002"),
            Accepted(T0.AddMinutes(32), MissionA),
            Objective(T0.AddMinutes(32), MissionA, "Deliver 0/7 SCU of Carbon to Baijini Point")));

        var contract = Assert.Single(tracker.State.Contracts);
        Assert.Equal(T0, contract.AcceptedUtc);
        Assert.Equal(4, Assert.Single(contract.Objectives).Delivered);
        Assert.Contains(notices, x => x.Text.StartsWith("Contract picked up again", StringComparison.Ordinal));
        Assert.Empty(tracker.Unconfirmed());
    }

    [Fact]
    public void AContractNotAnnouncedAfterARestartBecomesAQuestionAndThenGone()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(SessionLine(T0, "aaaaaaaa-0000-0000-0000-000000000001"), Accepted(T0, MissionA),
            Objective(T0, MissionA, "Deliver 0/7 SCU of Carbon to Baijini Point")));

        var second = T0.AddHours(2);
        tracker.Apply(Parse(SessionLine(second, "bbbbbbbb-0000-0000-0000-000000000002")));
        Assert.Empty(tracker.Unconfirmed());
        tracker.Apply([new LogQuantum(second.AddMinutes(4), "ANVL_Arrow", "", true)]);
        Assert.Equal(MissionA, Assert.Single(tracker.Unconfirmed()).MissionId);
        Assert.True(tracker.State.Contracts[0].IsActive);

        // A second full session without it: the game no longer has it. The player is not asked forever.
        var third = second.AddHours(2);
        tracker.Apply(Parse(SessionLine(third, "cccccccc-0000-0000-0000-000000000003")));
        Assert.True(tracker.State.Contracts[0].IsActive);
        tracker.Apply([new LogQuantum(third.AddMinutes(30), "ANVL_Arrow", "", true)]);
        third = third.AddHours(2);
        var notices = tracker.Apply(Parse(SessionLine(third, "dddddddd-0000-0000-0000-000000000004")));
        Assert.Equal(LoggedOutcome.Gone, tracker.State.Contracts[0].Outcome);
        Assert.Contains(notices, x => x.Text.Contains("No longer listed", StringComparison.Ordinal));

        // If the game does mention it again, it was only late.
        tracker.Apply(Parse(Accepted(third.AddMinutes(1), MissionA)));
        Assert.True(tracker.State.Contracts[0].IsActive);
    }

    [Fact]
    public void AShortSessionDoesNotCountAgainstAContract()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(SessionLine(T0, "aaaaaaaa-0000-0000-0000-000000000001"), Accepted(T0, MissionA)));
        tracker.Apply(Parse(SessionLine(T0.AddHours(1), "bbbbbbbb-0000-0000-0000-000000000002")));
        // The game crashed again within a minute of starting, before any login replay could come.
        tracker.Apply(Parse(SessionLine(T0.AddHours(1).AddMinutes(1), "cccccccc-0000-0000-0000-000000000003")));
        tracker.Apply(Parse(SessionLine(T0.AddHours(2), "dddddddd-0000-0000-0000-000000000004")));
        Assert.True(tracker.State.Contracts[0].IsActive);
    }

    [Fact]
    public void CommunityTrackerGetsCompletedHaulsOnceTheirAwardIsKnown()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(
            Accepted(T0, MissionA), Objective(T0.AddSeconds(1), MissionA, "Deliver 0/4 SCU of Agricium to Shubin Mining Facility SCD-1"),
            Accepted(T0, MissionB),
            Complete(T0.AddMinutes(10), MissionA)));

        // The award may still follow, and a contract with no cargo is not a haul.
        Assert.Empty(tracker.ForCommunityTracker());

        tracker.Apply(Parse(Awarded(T0.AddMinutes(10).AddSeconds(2), 45500), Complete(T0.AddMinutes(12), MissionB)));
        var ready = Assert.Single(tracker.ForCommunityTracker());
        Assert.Equal((MissionA, 4, 45500), (ready.MissionId, ready.TotalScu, ready.RewardAuec));

        ready.TrackerSubmitted = true;
        Assert.Empty(tracker.ForCommunityTracker());
    }

    [Fact]
    public void AwardsFollowTheirContractsInOrderAndTheFirstOutcomeStands()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(
            Accepted(T0, MissionA), Accepted(T0, MissionB),
            Complete(T0.AddMinutes(10), MissionA), Complete(T0.AddMinutes(10).AddSeconds(1), MissionB),
            Awarded(T0.AddMinutes(10).AddSeconds(2), 52500), Awarded(T0.AddMinutes(10).AddSeconds(2), 60750),
            $"{At(T0.AddMinutes(11))} [Notice] <EndMission> Ending mission for player. MissionId[{MissionA}] Player[Pilot] PlayerId[100] CompletionType[Fail] Reason[Mission Ended] [Team_MissionFeatures][Missions]"));

        Assert.Equal((LoggedOutcome.Completed, 52500), (tracker.State.Contracts[0].Outcome, tracker.State.Contracts[0].RewardAuec));
        Assert.Equal(60750, tracker.State.Contracts[1].RewardAuec);
    }

    [Fact]
    public void TheGamesOutcomeReplacesThePlayersLostGuess()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(Accepted(T0, MissionA)));
        tracker.MarkEnded(MissionA, LoggedOutcome.Lost, T0.AddMinutes(5));
        tracker.Apply(Parse($"{At(T0.AddMinutes(6))} [Notice] <MissionEnded> Received MissionEnded push message for: mission_id {MissionA} - mission_state MISSION_STATE_FAILED [Team_GameServices][Missions]"));
        Assert.Equal(LoggedOutcome.Failed, tracker.State.Contracts[0].Outcome);
    }

    [Fact]
    public void ATradeReadTwiceIsKeptOnce()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(Buy(T0, 168683, 600)));
        tracker.Apply(Parse(Buy(T0, 168683, 600)));
        var trade = Assert.Single(tracker.State.Trades);
        Assert.Equal("Compboard", trade.Commodity);
    }

    private static ContractScan Scan(DateTime captured, params (string Commodity, int Scu, string Destination)[] legs) => new()
    {
        Title = "Direct Extra Small Cargo Haul", Reward = 45500, CapturedAtUtc = captured, IsComplete = true, AvailabilityMinutes = 30,
        Cargo = legs.Select(x => new CargoLeg { Commodity = x.Commodity, Scu = x.Scu, Pickup = "Port Tressler", Destination = x.Destination }).ToList()
    };

    // The contracts of the checklist being flown.
    private static ContractScan[] Manifest(params ContractScan[] scans) => scans;

    [Fact]
    public void TicksAcceptedAndDeliveredRowsOnceAndLeavesAnUntickedRowAlone()
    {
        var scan = Scan(T0.AddMinutes(-2), ("Carbon", 3, "Everus Harbor"), ("Carbon", 4, "Port Tressler"));
        var fp = ContractIdentity.Fingerprint(scan);
        var manifest = Manifest(scan);
        var progress = new ExecutionProgress();
        var tracker = Tracker();
        tracker.Apply(Parse(Accepted(T0, MissionA),
            Objective(T0, MissionA, "Deliver 0/4 SCU of Carbon to Port Tressler", "dropoff_1"),
            Objective(T0, MissionA, "Deliver 0/3 SCU of Carbon to Everus Harbor", "dropoff_2")));

        var ticks = GameLogApplier.ExecutionTicks(manifest, progress, tracker.State.Contracts);
        Assert.Equal($"accept|{fp}", Assert.Single(ticks).Key);
        Assert.Equal(MissionA, progress.LogMissions[fp]);
        foreach (var tick in ticks) progress.LogApplied.Add(tick.Key);

        tracker.Apply(Parse(Objective(T0.AddMinutes(9), MissionA, "Deliver 4/4 SCU of Carbon to Port Tressler", "dropoff_1")));
        ticks = GameLogApplier.ExecutionTicks(manifest, progress, tracker.State.Contracts);
        // The Port Tressler objective is the second cargo leg of the planned contract.
        Assert.Equal([$"collect|{fp}|1", $"load|{fp}|1", $"unload|{fp}|1", $"deliver|{fp}|1"], ticks.Select(x => x.Key));
        Assert.Equal(4, ticks.Single(x => x.Key.StartsWith("load", StringComparison.Ordinal)).LoadedScu);
        foreach (var tick in ticks) progress.LogApplied.Add(tick.Key);

        // The player unticked a row; the contract completing does not put it back, but ticks the rest.
        tracker.Apply(Parse(Complete(T0.AddMinutes(20), MissionA)));
        ticks = GameLogApplier.ExecutionTicks(manifest, progress, tracker.State.Contracts);
        Assert.Equal([$"collect|{fp}|0", $"load|{fp}|0", $"unload|{fp}|0", $"deliver|{fp}|0"], ticks.Select(x => x.Key));
    }

    // The Red Wind haul of 16 Oct 2026, as the game logged it: accepted with a 5-minute offer timer, cargo
    // picked up at MIC-L4 a minute later, delivered at New Babbage twelve minutes after accepting.
    [Fact]
    public void ThePickupTicksCollectAndLoadAndTheDropOffTicksUnloadAndDeliver()
    {
        const string mission = "32fd876c-bbb6-4e1c-a65b-2106c9dd9bfc";
        var accepted = new DateTime(2026, 10, 16, 11, 29, 50, DateTimeKind.Utc);
        var scan = Scan(accepted.AddSeconds(-32), ("Ship Ammunition", 6, "NB Int. Spaceport on microTech"));
        var fp = ContractIdentity.Fingerprint(scan);
        var progress = new ExecutionProgress();
        var tracker = Tracker();
        tracker.Apply(Parse(
            Accepted(accepted, mission, "Red Wind Seeking New Haulers"),
            Objective(accepted, mission, "Deliver 0/6 SCU of Ship Ammunition to NB Int. Spaceport", "dropoff_1f934d6b-bc1b-48ee-b574-4ed09af4aa4c_0")));
        foreach (var tick in GameLogApplier.ExecutionTicks([scan], progress, tracker.State.Contracts)) progress.LogApplied.Add(tick.Key);

        tracker.Apply(Parse($"{At(accepted.AddSeconds(55))} [Notice] <ObjectiveUpserted> Received ObjectiveUpserted push message for: mission_id {mission} - objective_id pickup_1f934d6b-bc1b-48ee-b574-4ed09af4aa4c_0 - state MISSION_OBJECTIVE_STATE_COMPLETED - created 0 - flags=ShowInLog| [Team_GameServices][Missions]"));
        var ticks = GameLogApplier.ExecutionTicks([scan], progress, tracker.State.Contracts);
        Assert.Equal([$"collect|{fp}|0", $"load|{fp}|0"], ticks.Select(x => x.Key));
        Assert.Equal(6, ticks[1].LoadedScu);
        foreach (var tick in ticks) progress.LogApplied.Add(tick.Key);

        tracker.Apply(Parse($"{At(accepted.AddMinutes(11))} [Notice] <ObjectiveUpserted> Received ObjectiveUpserted push message for: mission_id {mission} - objective_id dropoff_1f934d6b-bc1b-48ee-b574-4ed09af4aa4c_0 - state MISSION_OBJECTIVE_STATE_COMPLETED - created 0 - flags=ShowInLog| [Team_GameServices][Missions]"));
        Assert.Equal([$"unload|{fp}|0", $"deliver|{fp}|0"], GameLogApplier.ExecutionTicks([scan], progress, tracker.State.Contracts).Select(x => x.Key));
    }

    [Fact]
    public void DoesNotMatchADifferentContractOrOneAcceptedBeforeTheScreenshot()
    {
        var tracker = Tracker();
        tracker.Apply(Parse(Accepted(T0, MissionA), Objective(T0, MissionA, "Deliver 0/7 SCU of Carbon to Baijini Point")));
        var progress = new ExecutionProgress();

        Assert.Empty(GameLogApplier.ExecutionTicks(Manifest(Scan(T0.AddMinutes(-1), ("Carbon", 6, "Baijini Point"))), progress, tracker.State.Contracts));
        Assert.Empty(GameLogApplier.ExecutionTicks(Manifest(Scan(T0.AddMinutes(-1), ("Carbon", 7, "Port Tressler"))), progress, tracker.State.Contracts));
        // An identical haul done earlier in the session is not the contract on today's screenshot.
        Assert.Empty(GameLogApplier.ExecutionTicks(Manifest(Scan(T0.AddHours(1), ("Carbon", 7, "Baijini Point"))), progress, tracker.State.Contracts));
        Assert.Single(GameLogApplier.ExecutionTicks(Manifest(Scan(T0.AddMinutes(-1), ("carbon", 7, "Baijini Point."))), progress, tracker.State.Contracts));
    }

    private static TradeRun Run(DateTime started, int scu = 6) => new("Anvil Arrow",
        new UexTerminal { Id = 1, Name = "Admin Office - Nyx Social Station", Nickname = "Nyx Social Station", StarSystemName = "Nyx" },
        2, "Levski", "Nyx", 10, "CompBoard", scu, 28000, 34000, $"{scu} x 1 SCU", null, "UEX", "High", started,
        saleOptions: [new(2, "Levski", "Nyx", "Cargo Office", 34000), new(3, "Ruin Station", "Pyro", "", 33000)]);

    [Fact]
    public void ABuyInSeveralGoesIsOnePurchaseOnceTheBuyingStops()
    {
        var run = Run(T0);
        var tracker = Tracker();
        tracker.Apply(Parse(Buy(T0.AddMinutes(5), 112456, 400), Buy(T0.AddMinutes(5).AddSeconds(17), 28114, 100)));

        Assert.Null(GameLogApplier.Purchase(run, tracker.State.Trades, T0.AddMinutes(5).AddSeconds(30)));
        var purchase = GameLogApplier.Purchase(run, tracker.State.Trades, T0.AddMinutes(6))!;
        Assert.Equal(5, purchase.Scu);
        Assert.Equal(28114, purchase.PricePerScu, 2);
        Assert.Equal(2, purchase.Trades.Count);

        // A buy from before the run was started is somebody else's cargo.
        Assert.Null(GameLogApplier.Purchase(Run(T0.AddMinutes(10)), tracker.State.Trades, T0.AddMinutes(20)));
    }

    [Fact]
    public void SalesAreNewOnlyOnceAndGoToTheBuyerTheKioskNames()
    {
        var run = Run(T0);
        var tracker = Tracker();
        tracker.Apply(Parse(Buy(T0.AddMinutes(5), 168683, 600), Sell(T0.AddMinutes(40), 207900, 6)));
        var purchase = GameLogApplier.Purchase(run, tracker.State.Trades, T0.AddMinutes(41))!;
        run.RecordPurchase(purchase.Scu, purchase.PricePerScu, purchase.Utc);

        var sale = Assert.Single(GameLogApplier.NewSales(run, tracker.State.Trades));
        Assert.Equal("Levski", GameLogApplier.SaleOption(run, sale.Shop).TerminalName);
        run.RecordSale(2, "Levski", 6, sale.PricePerScu, DateTime.SpecifyKind(sale.Utc, DateTimeKind.Utc));
        Assert.Empty(GameLogApplier.NewSales(run, tracker.State.Trades));
        Assert.True(run.IsCompleted);
        Assert.Equal("Levski", GameLogApplier.SaleOption(run, "SCShop_Admin_lt_base_g").TerminalName);
    }

    // Names as the contract screen (OCR) and the log wrote them on 16 Oct 2026.
    [Theory]
    [InlineData("Ambitious Dream Station at Crusader's LI Lagrange point", "CRU-L1 Ambitious Dream Station", true)]
    [InlineData("Shallow Fields Station at Crusader's L4 Lagrange point", "CRU-L4 Shallow Fields Station", true)]
    [InlineData("NB Int. Spaceport on microTech", "NB Int. Spaceport", true)]
    [InlineData("Seraphim Station", "Seraphim Station", true)]
    [InlineData("Beautiful Glen Station at Crusader's L5 Lagrange point", "CRU-L4 Shallow Fields Station", false)]
    [InlineData("HDMS-Oparei", "HDMS-Hadley", false)]
    [InlineData("Port Tressler", "Everus Harbor", false)]
    public void MatchesTheSamePlaceWrittenTwoWays(string screen, string log, bool same) =>
        Assert.Equal(same, GameLogApplier.SamePlace(screen, log));

    [Fact]
    public void FindsGameLogBesideTheScreenshotFolder() =>
        Assert.Equal(@"E:\RSI\StarCitizen\LIVE\Game.log", GameLogReader.Locate(@"E:\RSI\StarCitizen\LIVE\screenshots\"));
}
