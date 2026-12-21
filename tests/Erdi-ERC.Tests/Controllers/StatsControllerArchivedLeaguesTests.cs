using Erdi_ERC.Controllers;
using Erdi_ERC.Models;
using Erdi_ERC.Options;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// <see cref="StatsController.Erdi10"/> ist eine öffentliche Übersicht: archivierte Ligen
/// erscheinen weder in der Liga-Liste noch mit kommenden Kalender-Legs.
/// </summary>
public class StatsControllerArchivedLeaguesTests
{
    [Fact]
    public async Task Erdi10_liefertNurAktiveLigen_undKeineLegsArchivierterLigen()
    {
        using var ctx = new SqliteTestContext();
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

        var controller = new StatsController(
            ctx.Db,
            new StubWebHostEnvironment(),
            Microsoft.Extensions.Options.Options.Create(new ApplicationOptions()),
            Microsoft.Extensions.Options.Options.Create(new F1ScoringOptions()),
            NullLogger<StatsController>.Instance,
            new MemoryCache(new MemoryCacheOptions()));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = await controller.Erdi10();

        var view = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<Erdi10ViewModel>(view.Model);
        Assert.Equal("aktiv", Assert.Single(vm.Leagues).Id);
        var upcoming = Assert.IsAssignableFrom<Dictionary<string, List<RaceWeekendLeg>>>((object)controller.ViewBag.UpcomingLegsByLeague);
        Assert.Equal(new[] { "aktiv" }, upcoming.Keys.ToArray());
        Assert.Equal("aktiv", Assert.Single(upcoming["aktiv"]).LeagueId);
    }

    private sealed class StubWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Erdi-ERC.Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Testing";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
