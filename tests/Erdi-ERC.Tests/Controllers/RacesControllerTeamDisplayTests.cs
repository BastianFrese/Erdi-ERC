using Erdi_ERC.Controllers;
using Erdi_ERC.Data;
using Erdi_ERC.Models;
using Erdi_ERC.Options;
using Erdi_ERC.Services;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Anzeige der Zweier-Teams und des Autos je Rennen auf den öffentlichen Seiten:
/// <see cref="RacesController.LeagueResults"/> lädt Teams, TeamCars und GuestAssignments
/// (Alt-Ligen ohne Teams bleiben leer → Fallback auf die Constructors-Tabelle),
/// <see cref="RacesController.RaceDetail"/> liefert das gespeicherte Auto des Teams in
/// <see cref="RaceResultDetailRow.Car"/> — inkl. Reserve-Override und DNF-Zeilen.
/// </summary>
public class RacesControllerTeamDisplayTests
{
    private const int TeamA = 1;
    private const int TeamB = 2;

    private static RacesController BuildController(AppDbContext db)
    {
        var scoring = OptionsFactory.Create(new F1ScoringOptions());
        return new RacesController(
            db,
            OptionsFactory.Create(new ApplicationOptions()),
            new OverallConstructorsService(db, new MemoryCache(new MemoryCacheOptions()), scoring));
    }

    private static SqliteTestContext SeedTeamLeague(out int raceId)
    {
        var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Teams.AddRange(
            new Team { Id = TeamA, LeagueId = "l1", Name = "Boxenluder" },
            new Team { Id = TeamB, LeagueId = "l1", Name = "Pitcrew" });
        ctx.Db.DriverStandings.AddRange(
            new DriverStanding { LeagueId = "l1", Driver = "MainA", TeamId = TeamA, Team = "Boxenluder", Position = 1, Points = 25 },
            new DriverStanding { LeagueId = "l1", Driver = "MainA2", TeamId = TeamA, Team = "Boxenluder", Position = 2, Points = 18 },
            new DriverStanding { LeagueId = "l1", Driver = "MainB", TeamId = TeamB, Team = "Pitcrew", Position = 3, Points = 15 },
            new DriverStanding { LeagueId = "l1", Driver = "ReserveR", IsReserveDriver = true, ReserveForDriver = "MainA", Position = 4 });

        var race = new RaceResult
        {
            LeagueId = "l1",
            Date = new DateTime(2026, 9, 20),
            Track = "Monza",
            Winner = "MainA",
            Finishes = new List<RaceFinish>
            {
                new() { Driver = "MainA", Position = 1 },
                new() { Driver = "MainB", Position = 2 },
                new() { Driver = "ReserveR", Position = 3 },
                new() { Driver = "MainA2", Position = 0 }
            }
        };
        ctx.Db.RaceResults.Add(race);
        ctx.Db.SaveChanges();
        raceId = race.RowId;

        ctx.Db.RaceReserveAssignments.Add(new RaceReserveAssignment
        {
            RaceResultId = raceId,
            ReserveDriver = "ReserveR",
            MainDriver = "MainA"
        });
        ctx.Db.RaceGuestAssignments.Add(new RaceGuestAssignment
        {
            RaceResultId = raceId,
            GuestDriver = "GastG",
            MainDriver = "MainA"
        });
        ctx.Db.RaceTeamCars.Add(new RaceTeamCar
        {
            RaceResultId = raceId,
            TeamId = TeamA,
            Car = "Mercedes"
        });
        ctx.Db.SaveChanges();
        return ctx;
    }

    [Fact]
    public async Task RaceDetail_fillsCarForTeamDriverEmptyWithoutCar_andReserveGetsMainDriversCar()
    {
        using var ctx = SeedTeamLeague(out var raceId);
        var controller = BuildController(ctx.Db);

        var result = await controller.RaceDetail("l1", raceId);

        var view = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<RaceResultDetailViewModel>(view.Model);

        var mainA = Assert.Single(vm.Rows, r => r.Driver == "MainA");
        Assert.Equal("Boxenluder", mainA.Team);
        Assert.Equal("Mercedes", mainA.Car);

        // Team ohne gespeichertes Auto → leer.
        var mainB = Assert.Single(vm.Rows, r => r.Driver == "MainB");
        Assert.Equal("Pitcrew", mainB.Team);
        Assert.Equal(string.Empty, mainB.Car);

        // Ersatzfahrer mit Renn-Override für MainA bekommt das Auto von TeamA.
        var reserve = Assert.Single(vm.Rows, r => r.Driver == "ReserveR");
        Assert.Equal("Boxenluder", reserve.Team);
        Assert.Equal("Mercedes", reserve.Car);

        // Auch DNF-Zeilen tragen das Auto des Teams.
        var dnf = Assert.Single(vm.Rows, r => r.Driver == "MainA2" && r.Position == 0);
        Assert.Equal("Mercedes", dnf.Car);
    }

    [Fact]
    public async Task LeagueResults_loadsTeamsTeamCarsAndGuestAssignments_forTeamLeague()
    {
        using var ctx = SeedTeamLeague(out _);
        var controller = BuildController(ctx.Db);

        var result = await controller.LeagueResults("l1");

        var view = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<LeagueResultsViewModel>(view.Model);

        Assert.Equal(new[] { "Boxenluder", "Pitcrew" }, vm.League.Teams.Select(t => t.Name).OrderBy(n => n));
        Assert.Equal(4, vm.League.Standings.Count);

        var race = Assert.Single(vm.Races);
        var car = Assert.Single(race.TeamCars);
        Assert.Equal(TeamA, car.TeamId);
        Assert.Equal("Mercedes", car.Car);
        Assert.Equal(4, race.Finishes.Count);
        var guest = Assert.Single(race.GuestAssignments);
        Assert.Equal("GastG", guest.GuestDriver);
        Assert.Equal("MainA", guest.MainDriver);
    }

    [Fact]
    public async Task LeagueResults_legacyLeagueWithoutTeams_staysEmptyForConstructorsFallback()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "legacy", Name = "Altliga" });
        ctx.Db.DriverStandings.Add(new DriverStanding
        {
            LeagueId = "legacy",
            Driver = "Fahrer X",
            Team = "Ferrari",
            Position = 1,
            Points = 25
        });
        ctx.Db.RaceResults.Add(new RaceResult
        {
            LeagueId = "legacy",
            Date = new DateTime(2025, 5, 1),
            Track = "Imola",
            Winner = "Fahrer X",
            Finishes = new List<RaceFinish> { new() { Driver = "Fahrer X", Position = 1 } }
        });
        ctx.Db.SaveChanges();
        var controller = BuildController(ctx.Db);

        var result = await controller.LeagueResults("legacy");

        var view = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<LeagueResultsViewModel>(view.Model);

        Assert.Empty(vm.League.Teams);
        var race = Assert.Single(vm.Races);
        Assert.Empty(race.TeamCars);
        Assert.Single(race.Finishes);
    }
}
