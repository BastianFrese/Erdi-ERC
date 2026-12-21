using Erdi_ERC.Controllers;
using Erdi_ERC.Data;
using Erdi_ERC.Models;
using Erdi_ERC.Options;
using Erdi_ERC.Services;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;
using Harness = Erdi_ERC.Tests.Infrastructure.AdminCommunityTestHarness;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Auto je Team beim Rennen: Speichern (kanonischer Name), Ändern, Leeren, Löschen und
/// Undo. RaceTeamCars hängen an (RaceResultId, TeamId) und dürfen nur Teams der eigenen
/// Liga und Autos aus <see cref="Erdi_ERC.Helpers.F1TeamsHelper"/> enthalten.
/// </summary>
public class AdminLeagueControllerRaceTeamCarTests
{
    private const int TeamA = 1;      // l1
    private const int TeamB = 2;      // l1
    private const int TeamC = 3;      // l1
    private const int ForeignTeam = 99; // l2

    private static AdminLeagueController BuildController(AppDbContext db)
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
        ctrl.TempData = new TempDataDictionary(new DefaultHttpContext(), new Harness.NullTempDataProvider());
        TestAuthHelper.AttachContext(ctrl, TestAuthHelper.CreateAdminContext("admin1", "AdminUser"));
        return ctrl;
    }

    private static async Task<SqliteTestContext> SeedLeagueAsync()
    {
        var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "L1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "L2" });
        ctx.Db.Teams.AddRange(
            new Team { Id = TeamA, LeagueId = "l1", Name = "Boxenluder" },
            new Team { Id = TeamB, LeagueId = "l1", Name = "Pitcrew" },
            new Team { Id = TeamC, LeagueId = "l1", Name = "Reifenflüsterer" },
            new Team { Id = ForeignTeam, LeagueId = "l2", Name = "Fremdteam" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Driver = "Alpha" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Driver = "Bravo" });
        await ctx.Db.SaveChangesAsync();
        return ctx;
    }

    private static AdminLeagueController.TeamCarInput Input(int teamId, string? car) => new() { TeamId = teamId, Car = car };

    [Fact]
    public async Task SaveEnteredRace_storesCanonicalCar_ignoresUnknownCarForeignTeamAndEmpty()
    {
        using var ctx = await SeedLeagueAsync();
        var ctrl = BuildController(ctx.Db);

        var result = await ctrl.SaveEnteredRace(
            leagueId: "l1",
            date: new DateTime(2026, 9, 20),
            track: "Monza",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null,
            teamCars: new[]
            {
                Input(TeamA, "  mercedes "),
                Input(TeamB, ""),
                Input(TeamC, "Gibtsnicht"),
                Input(ForeignTeam, "Ferrari")
            });

        Assert.IsType<RedirectToActionResult>(result);

        await using var verify = ctx.NewContext();
        var rows = await verify.RaceTeamCars.AsNoTracking().ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal(TeamA, row.TeamId);
        Assert.Equal("Mercedes", row.Car);
    }

    [Fact]
    public async Task UpdateEnteredRace_changesCar_andClearsRowOnEmpty()
    {
        using var ctx = await SeedLeagueAsync();
        var ctrl = BuildController(ctx.Db);

        await ctrl.SaveEnteredRace(
            leagueId: "l1",
            date: new DateTime(2026, 9, 20),
            track: "Monza",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null,
            teamCars: new[] { Input(TeamA, "Mercedes"), Input(TeamB, "Ferrari") });

        var rowId = (await ctx.NewContext().RaceResults.AsNoTracking().SingleAsync()).RowId;

        await ctrl.UpdateEnteredRace(
            rowId: rowId,
            leagueId: "l1",
            date: new DateTime(2026, 9, 20),
            track: "Monza",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null,
            teamCars: new[] { Input(TeamA, "alpine"), Input(TeamB, "") });

        await using var verify = ctx.NewContext();
        var row = Assert.Single(await verify.RaceTeamCars.AsNoTracking().ToListAsync());
        Assert.Equal(TeamA, row.TeamId);
        Assert.Equal("Alpine", row.Car);
    }

    [Fact]
    public async Task UpdateEnteredRace_replacesOldAssignments_andLeavesOmittedTeamUntouched()
    {
        using var ctx = await SeedLeagueAsync();
        var ctrl = BuildController(ctx.Db);

        await ctrl.SaveEnteredRace(
            leagueId: "l1",
            date: new DateTime(2026, 9, 20),
            track: "Monza",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null,
            teamCars: new[] { Input(TeamA, "Mercedes"), Input(TeamB, "Ferrari") });

        var rowId = (await ctx.NewContext().RaceResults.AsNoTracking().SingleAsync()).RowId;

        // TeamA wird ersetzt, TeamC kommt neu hinzu, TeamB fehlt im Input → bleibt stehen.
        await ctrl.UpdateEnteredRace(
            rowId: rowId,
            leagueId: "l1",
            date: new DateTime(2026, 9, 20),
            track: "Monza",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null,
            teamCars: new[] { Input(TeamA, "McLaren"), Input(TeamC, "Audi") });

        await using var verify = ctx.NewContext();
        var rows = await verify.RaceTeamCars.AsNoTracking().OrderBy(r => r.TeamId).ToListAsync();
        Assert.Collection(rows,
            r => { Assert.Equal(TeamA, r.TeamId); Assert.Equal("McLaren", r.Car); },
            r => { Assert.Equal(TeamB, r.TeamId); Assert.Equal("Ferrari", r.Car); },
            r => { Assert.Equal(TeamC, r.TeamId); Assert.Equal("Audi", r.Car); });
    }

    [Fact]
    public async Task DeleteAndUndo_roundTrip_keepsTeamCars()
    {
        using var ctx = await SeedLeagueAsync();
        var ctrl = BuildController(ctx.Db);

        await ctrl.SaveEnteredRace(
            leagueId: "l1",
            date: new DateTime(2026, 9, 20),
            track: "Monza",
            fastestLapDriver: null,
            positions: new[] { "Alpha", "Bravo" },
            raceTimes: new[] { "1:30.000", "1:31.000" },
            penaltySeconds: null,
            dnfDrivers: null,
            reserveDrivers: null,
            reserveMainDrivers: null,
            teamCars: new[] { Input(TeamA, "Mercedes"), Input(TeamB, "Ferrari") });

        var rowId = (await ctx.NewContext().RaceResults.AsNoTracking().SingleAsync()).RowId;

        using (var deleteDb = ctx.NewContext())
        {
            var deleteCtrl = BuildController(deleteDb);
            await deleteCtrl.DeleteRace(rowId, "l1");
        }

        await using (var afterDelete = ctx.NewContext())
        {
            Assert.Empty(afterDelete.RaceResults);
            Assert.Empty(afterDelete.RaceTeamCars);
            Assert.Equal(1, await afterDelete.RaceUndoEntries.CountAsync());
        }

        var undoId = (await ctx.NewContext().RaceUndoEntries.AsNoTracking().SingleAsync()).Id;

        using (var undoDb = ctx.NewContext())
        {
            var undoCtrl = BuildController(undoDb);
            await undoCtrl.UndoDeleteRace(undoId);
        }

        await using var verify = ctx.NewContext();
        var restored = await verify.RaceResults.AsNoTracking().Include(r => r.TeamCars).SingleAsync();
        var cars = restored.TeamCars.OrderBy(c => c.TeamId).ToList();
        Assert.Collection(cars,
            c => { Assert.Equal(TeamA, c.TeamId); Assert.Equal("Mercedes", c.Car); },
            c => { Assert.Equal(TeamB, c.TeamId); Assert.Equal("Ferrari", c.Car); });
    }

    [Fact]
    public async Task UndoDeleteRace_afterTeamDeleted_skipsOrphanedTeamCar_andRestoresRaceWithFinishes()
    {
        using var ctx = await SeedLeagueAsync();

        using (var saveDb = ctx.NewContext())
        {
            await BuildController(saveDb).SaveEnteredRace(
                leagueId: "l1",
                date: new DateTime(2026, 9, 20),
                track: "Monza",
                fastestLapDriver: null,
                positions: new[] { "Alpha", "Bravo" },
                raceTimes: new[] { "1:30.000", "1:31.000" },
                penaltySeconds: null,
                dnfDrivers: null,
                reserveDrivers: null,
                reserveMainDrivers: null,
                teamCars: new[] { Input(TeamA, "Mercedes"), Input(TeamB, "Ferrari") });
        }

        var rowId = (await ctx.NewContext().RaceResults.AsNoTracking().SingleAsync()).RowId;

        using (var deleteRaceDb = ctx.NewContext())
        {
            await BuildController(deleteRaceDb).DeleteRace(rowId, "l1");
        }

        // DeleteRace entfernt die RaceTeamCars — TeamA darf jetzt gelöscht werden.
        using (var deleteTeamDb = ctx.NewContext())
        {
            var result = await BuildController(deleteTeamDb).DeleteTeam(TeamA, "l1");
            Assert.IsType<RedirectToActionResult>(result);
        }

        await using (var afterDelete = ctx.NewContext())
        {
            Assert.False(await afterDelete.Teams.AsNoTracking().AnyAsync(t => t.Id == TeamA));
            Assert.Empty(await afterDelete.RaceTeamCars.AsNoTracking().ToListAsync());
        }

        var undoId = (await ctx.NewContext().RaceUndoEntries.AsNoTracking().SingleAsync()).Id;

        using (var undoDb = ctx.NewContext())
        {
            var result = await BuildController(undoDb).UndoDeleteRace(undoId);
            Assert.IsType<RedirectToActionResult>(result);
        }

        await using var verify = ctx.NewContext();
        var restored = await verify.RaceResults.AsNoTracking()
            .Include(r => r.Finishes)
            .Include(r => r.TeamCars)
            .SingleAsync();
        Assert.Equal(2, restored.Finishes.Count);
        var car = Assert.Single(restored.TeamCars);
        Assert.Equal(TeamB, car.TeamId);
        Assert.Equal("Ferrari", car.Car);
        Assert.False(await verify.RaceTeamCars.AsNoTracking().AnyAsync(c => c.TeamId == TeamA));

        var undo = await verify.RaceUndoEntries.AsNoTracking().SingleAsync(x => x.Id == undoId);
        Assert.True(undo.IsUsed);
        Assert.NotNull(undo.UsedAt);
    }
}
