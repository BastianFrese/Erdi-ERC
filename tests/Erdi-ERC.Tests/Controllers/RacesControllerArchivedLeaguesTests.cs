using Erdi_ERC.Controllers;
using Erdi_ERC.Data;
using Erdi_ERC.Models;
using Erdi_ERC.Options;
using Erdi_ERC.Services;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Archivierte Ligen verschwinden aus den öffentlichen Übersichten:
/// <see cref="RacesController.Results"/> listet nur aktive Ligen und zählt
/// Kalenderlegs nur für aktive Ligen; <see cref="RacesController.RaceCalendar"/>
/// ignoriert Legs archivierter Ligen.
/// </summary>
public class RacesControllerArchivedLeaguesTests
{
    private static RacesController BuildController(AppDbContext db)
    {
        var scoring = OptionsFactory.Create(new F1ScoringOptions());
        var controller = new RacesController(
            db,
            OptionsFactory.Create(new ApplicationOptions()),
            new OverallConstructorsService(db, new MemoryCache(new MemoryCacheOptions()), scoring));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private static void SeedLeagues(SqliteTestContext ctx)
    {
        ctx.Db.Leagues.AddRange(
            new League { Id = "aktiv", Name = "Aktiv Liga" },
            new League { Id = "alt", Name = "Alt Liga", IsArchived = true });
        ctx.Db.DriverStandings.AddRange(
            new DriverStanding { LeagueId = "aktiv", Driver = "Aktiv Fahrer", Position = 1, Points = 25 },
            new DriverStanding { LeagueId = "alt", Driver = "Alt Fahrer", Position = 1, Points = 25 });
        ctx.Db.RaceWeekends.Add(new RaceWeekend
        {
            Order = 1,
            Track = "Monza",
            DistancePercent = 100,
            Legs = new List<RaceWeekendLeg>
            {
                new() { LeagueId = "aktiv", Date = DateTime.Today.AddDays(3) },
                new() { LeagueId = "alt", Date = DateTime.Today.AddDays(4) }
            }
        });
        ctx.Db.SaveChanges();
    }

    [Fact]
    public async Task Results_liefertNurAktiveLigen_undKalenderzahlenAktiverLigen()
    {
        using var ctx = new SqliteTestContext();
        SeedLeagues(ctx);
        var controller = BuildController(ctx.Db);

        var result = await controller.Results();

        var view = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<Erdi10ViewModel>(view.Model);
        var league = Assert.Single(vm.Leagues);
        Assert.Equal("aktiv", league.Id);
        Assert.Equal(1, vm.CalendarRaceCounts["aktiv"]);
        Assert.False(vm.CalendarRaceCounts.ContainsKey("alt"));
    }

    [Fact]
    public async Task RaceCalendar_ignoriertLegs_archivierterLigen()
    {
        using var ctx = new SqliteTestContext();
        SeedLeagues(ctx);
        var controller = BuildController(ctx.Db);

        var result = await controller.RaceCalendar();

        Assert.IsType<ViewResult>(result);
        var leagues = Assert.IsAssignableFrom<List<League>>((object)controller.ViewBag.Leagues);
        Assert.Equal("aktiv", Assert.Single(leagues).Id);
        var weekends = Assert.IsAssignableFrom<List<RaceWeekend>>((object)controller.ViewBag.Weekends);
        var leg = Assert.Single(weekends.SelectMany(w => w.Legs));
        Assert.Equal("aktiv", leg.LeagueId);
    }
}
