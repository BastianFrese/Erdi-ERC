using Erdi_ERC.Controllers;
using Erdi_ERC.Models;
using Erdi_ERC.Services;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Tests für <see cref="AdminLeagueManagementController.CloneLeague"/> (Teams + TeamId
/// werden in die neue Liga kopiert) und <see cref="AdminLeagueManagementController.EditLeague"/>
/// (lädt die Teams der Liga).
/// </summary>
public class AdminLeagueManagementCloneLeagueTests
{
    private static AdminLeagueManagementController BuildController(SqliteTestContext ctx)
    {
        var cache = new StaticDataCache(ctx.Db, new MemoryCache(new MemoryCacheOptions()));
        var ctrl = new AdminLeagueManagementController(
            ctx.Db,
            new NoopStats(),
            new NoopAudit(),
            cache,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<AdminLeagueManagementController>.Instance);
        ctrl.TempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider());
        TestAuthHelper.AttachContext(ctrl, TestAuthHelper.CreateAdminContext("admin1", "Admin"));
        return ctrl;
    }

    [Fact]
    public async Task CloneLeague_copiesTeamsAndTeamAssignments()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "src", Name = "Quelle" });
        var boxenluder = new Team { LeagueId = "src", Name = "Boxenluder" };
        var raketen = new Team { LeagueId = "src", Name = "Raketen" };
        ctx.Db.Teams.AddRange(boxenluder, raketen);
        ctx.Db.SaveChanges();

        ctx.Db.DriverStandings.AddRange(
            new DriverStanding { LeagueId = "src", Position = 1, Driver = "Max", Team = "Boxenluder", TeamId = boxenluder.Id, DriverNumber = 1 },
            new DriverStanding { LeagueId = "src", Position = 2, Driver = "Lewis", Team = "Boxenluder", TeamId = boxenluder.Id, DriverNumber = 2 },
            new DriverStanding { LeagueId = "src", Position = 3, Driver = "Ben", Team = "Raketen", TeamId = raketen.Id, DriverNumber = 3 },
            new DriverStanding { LeagueId = "src", Position = 4, Driver = "Ersatz", Team = "", IsReserveDriver = true, ReserveForDriver = "Max" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.CloneLeague("src", "Saison 2027", null);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("EditLeague", redirect.ActionName);
        Assert.Equal("saison-2027", redirect.RouteValues!["id"]);

        using var verify = ctx.NewContext();
        var clonedTeams = await verify.Teams.Where(t => t.LeagueId == "saison-2027").ToListAsync();
        Assert.Equal(2, clonedTeams.Count);
        Assert.Contains(clonedTeams, t => t.Name == "Boxenluder");
        Assert.Contains(clonedTeams, t => t.Name == "Raketen");
        var newBoxenluder = clonedTeams.Single(t => t.Name == "Boxenluder");
        var newRaketen = clonedTeams.Single(t => t.Name == "Raketen");
        Assert.NotEqual(boxenluder.Id, newBoxenluder.Id);
        Assert.NotEqual(raketen.Id, newRaketen.Id);

        var clonedStandings = await verify.DriverStandings.Where(s => s.LeagueId == "saison-2027").ToListAsync();
        var max = clonedStandings.Single(s => s.Driver == "Max");
        var lewis = clonedStandings.Single(s => s.Driver == "Lewis");
        var ben = clonedStandings.Single(s => s.Driver == "Ben");
        var reserve = clonedStandings.Single(s => s.Driver == "Ersatz");
        Assert.Equal(newBoxenluder.Id, max.TeamId);
        Assert.Equal("Boxenluder", max.Team);
        Assert.Equal(newBoxenluder.Id, lewis.TeamId);
        Assert.Equal(newRaketen.Id, ben.TeamId);
        Assert.Equal("Raketen", ben.Team);
        Assert.Null(reserve.TeamId);
    }

    [Fact]
    public async Task CloneLeague_legacyLeagueWithoutTeams_keepsTeamText()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "src", Name = "Alt" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "src", Position = 1, Driver = "Max", Team = "Ferrari" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.CloneLeague("src", "Kopie", null);

        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync(t => t.LeagueId == "kopie"));
        var copied = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "kopie");
        Assert.Equal("Ferrari", copied.Team);
        Assert.Null(copied.TeamId);
    }

    [Fact]
    public async Task EditLeague_loadsTeams()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Teams.Add(new Team { LeagueId = "l1", Name = "Boxenluder" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.EditLeague("l1");

        var view = Assert.IsType<ViewResult>(result);
        var league = Assert.IsType<League>(view.Model);
        Assert.Contains(league.Teams, t => t.Name == "Boxenluder");
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────

    private sealed class NullTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }

    private sealed class NoopAudit : IAdminAuditService
    {
        public Task LogAsync(string action, string entityType, string entityId, string details) => Task.CompletedTask;
        public Task LogAndSaveAsync(string action, string entityType, string entityId, string details) => Task.CompletedTask;
    }

    private sealed class NoopStats : IStatsService
    {
        public Task RebuildLeagueStandingsAsync(string leagueId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RebuildAllLeagueStandingsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
