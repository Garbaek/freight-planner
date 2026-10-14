namespace FreightCopilot.Tests;

public class SellFinderTests
{
    private static readonly DateTime Now = new(2026, 10, 14, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(48);
    private const int Gold = 33;
    private static readonly UexTerminal RatsNest = new() { Id = 501, Nickname = "Rat's Nest", StarSystemName = "Pyro", PlanetName = "Pyro V" };
    private static readonly UexTerminal Ruin = new() { Id = 502, Nickname = "Ruin Station", StarSystemName = "Pyro", PlanetName = "Pyro VI" };
    private static readonly UexTerminal Checkmate = new() { Id = 503, Nickname = "Checkmate", StarSystemName = "Pyro", PlanetName = "Pyro II" };
    private static readonly UexTerminal Levski = new() { Id = 778, Nickname = "Levski", StarSystemName = "Nyx" };
    private static readonly UexTerminal[] Terminals = [RatsNest, Ruin, Checkmate, Levski];

    private static readonly Dictionary<(int, int), UexPrice> Uex = new()
    {
        [(501, Gold)] = Sells(501, 5_800, 0, -20),
        [(502, Gold)] = Sells(502, 6_400, 4, -5),
        [(503, Gold)] = Sells(503, 6_100, 100, -30),
        [(778, Gold)] = Sells(778, 9_000, 100, -2)
    };

    private static UexPrice Sells(int terminal, double price, double demand, double hoursAgo) => new()
    {
        IdTerminal = terminal, IdCommodity = Gold, PriceSell = price, ScuSell = demand,
        DateModified = new DateTimeOffset(Now.AddHours(hoursAgo)).ToUnixTimeSeconds()
    };

    private static SellOptionList Find(PriceMode mode = PriceMode.Combined, IEnumerable<MarketObservation>? mine = null, bool otherSystems = false, int scu = 12) =>
        SellFinder.Find(RatsNest, Gold, scu, Terminals, otherSystems, mode, new LocalPrices(mine ?? []), (t, c) => Uex.GetValueOrDefault((t, c)),
            new Dictionary<int, double> { [Ruin.Id] = 24, [Checkmate.Id] = 51 }, Now, MaxAge);

    [Fact]
    public void Ranks_by_what_the_cargo_brings_and_limits_to_the_reported_demand()
    {
        var (options, elsewhere) = Find();

        Assert.Equal(1, elsewhere);
        Assert.Equal(["Checkmate", "Rat's Nest", "Ruin Station"], options.Select(x => x.Terminal.Label));
        Assert.Equal(12 * 6_100, options[0].Revenue);
        // Ruin pays most per SCU but reportedly takes only 4.
        var ruin = options[2];
        Assert.Equal(4, ruin.SellableScu);
        Assert.Equal(4 * 6_400, ruin.Revenue);
        Assert.Equal(24, ruin.Distance);
    }

    [Fact]
    public void Marks_the_location_itself_and_treats_missing_demand_as_unknown()
    {
        var here = Find().Options.Single(x => x.IsHere);

        Assert.Equal(RatsNest.Id, here.Terminal.Id);
        Assert.Equal(12, here.SellableScu);
        Assert.Equal(0, here.Distance);
    }

    [Fact]
    public void Other_star_systems_are_counted_until_asked_for()
    {
        var options = Find(otherSystems: true).Options;

        Assert.Equal("Levski", options[0].Terminal.Label);
        Assert.Null(options[0].Distance);
    }

    [Fact]
    public void A_fresh_own_price_replaces_uex_and_my_prices_only_uses_nothing_else()
    {
        var mine = new MarketObservation
        {
            StarSystem = "Pyro", TerminalId = RatsNest.Id, TerminalName = "Rat's Nest", CommodityId = Gold, CommodityName = "Gold",
            PriceSell = 7_000, ObservedUtc = Now.AddHours(-1), Source = PriceSource.Screenshot, Verified = true
        };

        var both = Find(mine: [mine]).Options;
        Assert.Equal("Rat's Nest", both[0].Terminal.Label);
        Assert.True(both[0].Sell.IsLocal);

        var own = Find(PriceMode.LocalOnly, [mine]).Options;
        Assert.Equal(["Rat's Nest"], own.Select(x => x.Terminal.Label));
    }

    [Fact]
    public void Distances_keep_the_shortest_route_per_destination()
    {
        var distances = SellFinder.Distances(
        [
            new UexRoute { IdTerminalDestination = Ruin.Id, Distance = 30 },
            new UexRoute { IdTerminalDestination = Ruin.Id, Distance = 24 },
            new UexRoute { IdTerminalDestination = Checkmate.Id }
        ]);

        Assert.Equal(new Dictionary<int, double> { [Ruin.Id] = 24 }, distances);
    }
}
