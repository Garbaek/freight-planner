namespace FreightCopilot.Tests;

// Checked hauling jobs with more cargo than the hold are flown as several trips instead of being refused.
public class ManifestOptimizerTests
{
    private static readonly DateTime Now = new(2026, 10, 17, 18, 0, 0, DateTimeKind.Utc);
    private static readonly ShipProfile Nomad = ShipCatalog.Find(ShipCatalog.Load(AppContext.BaseDirectory), "Consolidated Outland Nomad")!;
    private const string Teasa = "Teasa Spaceport — Lorville, Hurston";

    private static ContractScan Job(string file, int reward, int? crate, params (string Commodity, int Scu, string From, string To)[] cargo) => new()
    {
        Title = $"Haul {file}", Reward = reward, MaxContainerScu = crate, AvailabilityMinutes = 117, CapturedAtUtc = Now,
        IsComplete = true, SourceFile = file, SelectedForPlan = true,
        Cargo = cargo.Select(x => new CargoLeg { Commodity = x.Commodity, Scu = x.Scu, Pickup = x.From, Destination = x.To }).ToList()
    };

    // The contract from the bug report: 66 SCU from Ruin Station to Teasa in a 24 SCU Nomad.
    private static ContractScan RuinToTeasa(int? crate = 4) => Job("ruin.jpg", 308_250, crate, ("Waste", 66, "Ruin Station", Teasa));

    [Fact]
    public void A_checked_contract_larger_than_the_hold_is_planned_as_full_trips()
    {
        var manifest = ManifestOptimizer.BuildSelected([RuinToTeasa()], Nomad, Now);

        Assert.True(manifest.IsMultiTrip);
        Assert.Equal([24, 24, 18], manifest.Trips.Select(x => x.Scu));
        Assert.Equal(["Ruin Station", Teasa, "Ruin Station", Teasa, "Ruin Station", Teasa], manifest.LocalRoute);
        Assert.Equal([(0, 1), (2, 3), (4, 5)], manifest.Trips.Select(x => (x.FirstStop, x.LastStop)));
        Assert.True(manifest.HeadroomMinutes >= 0);
    }

    [Fact]
    public void Every_trip_picks_up_and_drops_off_its_own_part()
    {
        var manifest = ManifestOptimizer.BuildSelected([RuinToTeasa()], Nomad, Now);
        var steps = ManifestOptimizer.BuildRouteGuide(manifest.LocalRoute, manifest);

        Assert.Equal(6, steps.Count);
        Assert.Equal(["Pick up 24 SCU Waste for " + Teasa + " (crates: " + CratePlanner.Describe(24, 4) + ") — trip 1 of 3"], steps[0].Pickups);
        Assert.Equal([$"Drop off 24 SCU Waste ({308_250:N0} aUEC job) — trip 1 of 3"], steps[1].Deliveries);
        Assert.Contains("trip 2 of 3", Assert.Single(steps[2].Pickups));
        Assert.Equal([$"Drop off 18 SCU Waste ({308_250:N0} aUEC job) — trip 3 of 3"], steps[5].Deliveries);
        Assert.Equal(66, steps.SelectMany(x => x.Deliveries).Sum(x => int.Parse(x.Split(' ')[2])));
        Assert.All(steps.Where((_, i) => i % 2 == 0), x => Assert.NotEmpty(x.Packing));
    }

    [Fact]
    public void The_plan_text_shows_the_trips_instead_of_refusing_the_contract()
    {
        var scan = RuinToTeasa();
        var manifest = ManifestOptimizer.BuildSelected([scan], Nomad, Now);
        var text = ManifestOptimizer.Format(manifest, Nomad, [scan]);

        Assert.DoesNotContain("NO AUTOMATIC ACCEPTANCE", text);
        Assert.Contains("Cargo: 66 SCU in 3 trips — 24 + 24 + 18 SCU, up to 24 SCU per trip", text);
        Assert.Contains("— TRIP 3 OF 3: 18 SCU —", text);
        Assert.Equal("66 SCU in 3 trips of up to 24 SCU", ManifestOptimizer.CargoSummary(manifest, Nomad));
    }

    [Fact]
    public void A_suggested_run_says_how_to_plan_a_contract_larger_than_the_hold()
    {
        var scan = RuinToTeasa();
        scan.SelectedForPlan = false;
        var manifest = ManifestOptimizer.Build([scan], Nomad, Now);
        var text = ManifestOptimizer.Format(manifest, Nomad, [scan]);

        Assert.Empty(manifest.Contracts);
        Assert.Contains("needs 3 trips in the Consolidated Outland Nomad: check it alone and press Plan checked jobs", text);
    }

    [Fact]
    public void Trips_hold_only_the_crates_that_fit_the_cargo_grid()
    {
        // Eight-SCU crates are two cells wide every way, so the Nomad's three-wide grid takes two of them.
        var manifest = ManifestOptimizer.BuildSelected([RuinToTeasa(crate: 8)], Nomad, Now);

        Assert.Equal([16, 16, 16, 18], manifest.Trips.Select(x => x.Scu));
        Assert.All(manifest.Trips, trip => Assert.True(CratePlanner.Fits(
            [new ContractScan { MaxContainerScu = 8, Cargo = [new CargoLeg { Scu = trip.Scu }] }], Nomad.Grids)));
    }

    [Fact]
    public void Checked_jobs_that_fit_stay_a_single_trip()
    {
        var manifest = ManifestOptimizer.BuildSelected([Job("small.jpg", 40_000, 4, ("Waste", 20, "Ruin Station", Teasa))], Nomad, Now);

        Assert.False(manifest.IsMultiTrip);
        Assert.Empty(manifest.Trips);
        Assert.Equal(["Ruin Station", Teasa], manifest.LocalRoute);
    }

    [Fact]
    public void Several_checked_jobs_over_capacity_deliver_all_their_cargo()
    {
        var first = Job("a.jpg", 50_000, 4, ("Waste", 16, "Ruin Station", Teasa));
        var second = Job("b.jpg", 30_000, 4, ("Scrap", 8, "Ruin Station", "Checkmate"), ("Waste", 8, "Ruin Station", Teasa));
        var manifest = ManifestOptimizer.BuildSelected([first, second], Nomad, Now);
        var steps = ManifestOptimizer.BuildRouteGuide(manifest.LocalRoute, manifest);

        Assert.Equal([24, 8], manifest.Trips.Select(x => x.Scu));
        Assert.All(manifest.Trips, trip => Assert.True(trip.Scu <= Nomad.CapacityScu));
        Assert.Equal(32, steps.SelectMany(x => x.Deliveries).Sum(x => int.Parse(x.Split(' ')[2])));
        Assert.Equal(32, steps.SelectMany(x => x.Pickups).Sum(x => int.Parse(x.Split(' ')[2])));
    }

    [Fact]
    public void Cargo_that_never_fits_the_grid_is_still_refused()
    {
        // A 32-SCU crate is eight cells long; the Nomad's grid is four.
        Assert.Null(ManifestOptimizer.PlanTrips([Job("big.jpg", 90_000, 32, ("Waste", 32, "Ruin Station", Teasa))], Nomad));
    }
}
