namespace FreightCopilot;

// One terminal that buys the cargo. SellableScu is limited by the reported demand where there is a figure;
// Distance is null when neither UEX's routes nor the location say how far it is.
public sealed record SellOption(UexTerminal Terminal, PriceQuote Sell, int SellableScu, double? Distance, bool IsHere)
{
    public double Revenue => SellableScu * Sell.Price;
}

// The terminals worth showing, and how many more buy the cargo in another star system.
public sealed record SellOptionList(List<SellOption> Options, int Elsewhere);

// Answers "I am here with this much of a commodity, where do I sell it?" for cargo the player already has,
// such as a mission reward: there is no purchase price, so every terminal that pays anything is a candidate.
public static class SellFinder
{
    public static SellOptionList Find(UexTerminal here, int commodityId, int scu, IEnumerable<UexTerminal> terminals, bool otherSystems,
        PriceMode mode, LocalPrices local, Func<int, int, UexPrice?> uexPrice, IReadOnlyDictionary<int, double> distances,
        DateTime nowUtc, TimeSpan localMaxAge)
    {
        var options = new List<SellOption>();
        var elsewhere = 0;
        foreach (var terminal in terminals.DistinctBy(x => x.Id))
        {
            var sell = PriceSelector.Pick(mode, uexPrice(terminal.Id, commodityId)?.Quote(buy: false), local.Quote(terminal.Id, commodityId, buy: false), nowUtc, localMaxAge);
            if (sell is null) continue;
            var isHere = terminal.Id == here.Id;
            if (!isHere && !otherSystems && !string.Equals(terminal.StarSystemName, here.StarSystemName, StringComparison.OrdinalIgnoreCase))
            {
                elsewhere++;
                continue;
            }
            // Zero demand means there is no figure, not that the terminal takes nothing.
            var sellable = sell.Scu is > 0 ? (int)Math.Min(scu, sell.Scu.Value) : scu;
            options.Add(new SellOption(terminal, sell, sellable, isHere ? 0 : distances.TryGetValue(terminal.Id, out var distance) ? distance : null, isHere));
        }
        return new SellOptionList(options.OrderByDescending(x => x.Revenue).ThenBy(x => x.Distance ?? double.MaxValue).ToList(), elsewhere);
    }

    // Quantum distances from the location, taken from UEX's routes out of it: the shortest one listed per destination.
    public static Dictionary<int, double> Distances(IEnumerable<UexRoute> routesFromHere) => routesFromHere
        .Where(x => x.Distance is >= 0)
        .GroupBy(x => x.IdTerminalDestination)
        .ToDictionary(x => x.Key, x => x.Min(r => r.Distance!.Value));
}
