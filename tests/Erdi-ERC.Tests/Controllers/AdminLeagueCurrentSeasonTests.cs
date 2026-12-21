using Erdi_ERC.Controllers;
using Erdi_ERC.Data;
using Erdi_ERC.Models;
using Erdi_ERC.Options;
using Erdi_ERC.Services;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;
using Harness = Erdi_ERC.Tests.Infrastructure.AdminCommunityTestHarness;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Tests für die nachträgliche Saison-Zuordnung: Setzt der Admin <c>CurrentSeason</c>
/// erstmals, dürfen bestehende Rennen ohne Saison-Tag nicht aus der Tabelle fallen;
/// beim Bearbeiten eines alten Rennens erbt es die aktuelle Saison der Liga.
/// </summary>
public class AdminLeagueCurrentSeasonTests
{
    private static AdminLeagueManagementController BuildManagementController(
        AppDbContext db, IStatsService? stats = null)
    {
        var ctrl = new AdminLeagueManagementController(
            db,
            stats ?? new Harness.NoopStats(),
            new Harness.NoopAudit(),
            new Harness.NoopStaticCache(),
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<AdminLeagueManagementController>.Instance);
        var httpCtx = TestAuthHelper.CreateAdminContext("admin1", "Admin");
        TestAuthHelper.AttachContext(ctrl, httpCtx);
        ctrl.TempData = new TempDataDictionary(httpCtx, new Harness.NullTempDataProvider());
        return ctrl;
    }

    private static AdminLeagueController BuildLeagueController(AppDbContext db)
    {
        var cache = new StaticDataCache(db, new MemoryCache(new MemoryCacheOptions()));
        var profileService = new DriverProfileService(db, OptionsFactory.Create(new DriverMatchingOptions()));
        var ctrl = new AdminLeagueController(
            db,
            new Harness.NoopAudit(),
            profileService,
            new Harness.NoopWebhook(),
            new Harness.NoopStats(),
            cache);
        var httpCtx = TestAuthHelper.CreateAdminContext("admin1", "AdminUser");
        TestAuthHelper.AttachContext(ctrl, httpCtx);
        ctrl.TempData = new TempDataDictionary(httpCtx, new Harness.NullTempDataProvider());
        return ctrl;
    }

    private static async Task<int> AddRaceAsync(
        AppDbContext db, string leagueId, string track, DateTime date, string? season,
        params (string Driver, int Position)[] finishes)
    {
        var race = new RaceResult
        {
            LeagueId = leagueId,
            Track = track,
            Date = date,
            Season = season
        };
        foreach (var (driver, position) in finishes)
            race.Finishes.Add(new RaceFinish { Driver = driver, Position = position });
        db.RaceResults.Add(race);
        await db.SaveChangesAsync();
        return race.RowId;
    }

    [Fact]
    public async Task UpdateLeague_setsCurrentSeasonFirstTime_backfillsNullSeasonRacesAndKeepsPoints()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Driver = "Alpha" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Driver = "Bravo" });
        await AddRaceAsync(ctx.Db, "l1", "Monza", new DateTime(2026, 9, 1), null, ("Alpha", 1), ("Bravo", 2));
        await AddRaceAsync(ctx.Db, "l1", "Spa", new DateTime(2026, 9, 8), null, ("Alpha", 1), ("Bravo", 2));
        await AddRaceAsync(ctx.Db, "l1", "Old", new DateTime(2025, 9, 1), "2026", ("Bravo", 1), ("Alpha", 2));

        using var writeDb = ctx.NewContext();
        var stats = new StatsService(writeDb, OptionsFactory.Create(new F1ScoringOptions()));
        var ctrl = BuildManagementController(writeDb, stats);

        await ctrl.UpdateLeague("l1", "Liga", null, currentSeason: "2027");

        using var verify = ctx.NewContext();
        var races = await verify.RaceResults.AsNoTracking().ToListAsync();
        Assert.Equal(2, races.Count(r => r.Season == "2027"));
        Assert.Equal("2026", races.Single(r => r.Track == "Old").Season);

        var league = await verify.Leagues.AsNoTracking().SingleAsync(l => l.Id == "l1");
        Assert.Equal("2027", league.CurrentSeason);

        // Punkte kommen aus den beiden 2027-Rennen (25/21 je Rennen), nicht aus dem 2026-Rennen.
        var standings = await verify.DriverStandings.AsNoTracking().ToListAsync();
        Assert.Equal(50, standings.Single(s => s.Driver == "Alpha").Points);
        Assert.Equal(42, standings.Single(s => s.Driver == "Bravo").Points);
    }

    [Fact]
    public async Task UpdateLeague_changesCurrentSeason_doesNotTouchNullSeasonRaces()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga", CurrentSeason = "2027" });
        await AddRaceAsync(ctx.Db, "l1", "NullRace", new DateTime(2026, 9, 1), null);
        await AddRaceAsync(ctx.Db, "l1", "SeasonRace", new DateTime(2026, 9, 8), "2027");

        using var writeDb = ctx.NewContext();
        var ctrl = BuildManagementController(writeDb);

        await ctrl.UpdateLeague("l1", "Liga", null, currentSeason: "2028");

        using var verify = ctx.NewContext();
        var races = await verify.RaceResults.AsNoTracking().ToListAsync();
        Assert.Null(races.Single(r => r.Track == "NullRace").Season);
        Assert.Equal("2027", races.Single(r => r.Track == "SeasonRace").Season);
        Assert.Equal("2028", (await verify.Leagues.AsNoTracking().SingleAsync(l => l.Id == "l1")).CurrentSeason);
    }

    [Fact]
    public async Task UpdateEnteredRace_assignsCurrentSeasonOnlyWhenMissing()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga", CurrentSeason = "2027" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Driver = "Alpha" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Driver = "Bravo" });
        var nullSeasonRaceId = await AddRaceAsync(ctx.Db, "l1", "Monza", new DateTime(2026, 9, 1), null);
        var oldSeasonRaceId = await AddRaceAsync(ctx.Db, "l1", "Spa", new DateTime(2026, 9, 8), "2026");

        using var writeDb = ctx.NewContext();
        var ctrl = BuildLeagueController(writeDb);

        await ctrl.UpdateEnteredRace(
            rowId: nullSeasonRaceId,
            leagueId: "l1",
            date: new DateTime(2026, 9, 1),
            track: "Monza",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null);

        await ctrl.UpdateEnteredRace(
            rowId: oldSeasonRaceId,
            leagueId: "l1",
            date: new DateTime(2026, 9, 8),
            track: "Spa",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null);

        using var verify = ctx.NewContext();
        Assert.Equal("2027", (await verify.RaceResults.AsNoTracking().SingleAsync(r => r.RowId == nullSeasonRaceId)).Season);
        Assert.Equal("2026", (await verify.RaceResults.AsNoTracking().SingleAsync(r => r.RowId == oldSeasonRaceId)).Season);
    }
}
