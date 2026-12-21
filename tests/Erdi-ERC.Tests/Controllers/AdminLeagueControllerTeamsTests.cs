using Erdi_ERC.Controllers;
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

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Tests für die Team-Verwaltung im <see cref="AdminLeagueController"/>: Teams anlegen,
/// Fahrer zuordnen/entfernen, umbenennen und löschen — inklusive Text-Cache
/// <see cref="DriverStanding.Team"/> und Schutz gegen Löschen bei vorhandenen
/// <see cref="RaceTeamCar"/>-Zeilen.
/// </summary>
public class AdminLeagueControllerTeamsTests
{
    private static AdminLeagueController BuildController(SqliteTestContext ctx)
    {
        var memCache = new MemoryCache(new MemoryCacheOptions());
        var cache = new StaticDataCache(ctx.Db, memCache);
        var profileService = new DriverProfileService(ctx.Db, OptionsFactory.Create(new DriverMatchingOptions()));
        var ctrl = new AdminLeagueController(
            ctx.Db,
            new NoopAudit(),
            profileService,
            new NoopWebhook(),
            new NoopStats(),
            cache);
        ctrl.TempData = new TempDataDictionary(new DefaultHttpContext(), new NullTempDataProvider());
        TestAuthHelper.AttachContext(ctrl, TestAuthHelper.CreateAdminContext("admin1", "Admin"));
        return ctrl;
    }

    private static DriverStanding AddDriver(SqliteTestContext ctx, string leagueId, string name, int position, bool reserve = false)
    {
        var row = new DriverStanding
        {
            LeagueId = leagueId,
            Position = position,
            Driver = name,
            Team = reserve ? string.Empty : "AltTeam",
            IsReserveDriver = reserve
        };
        ctx.Db.DriverStandings.Add(row);
        return row;
    }

    // ── Anlegen ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SaveTeam_createsTeamAssignsTwoDriversAndTeamText()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var max = AddDriver(ctx, "l1", "Max", 1);
        var lewis = AddDriver(ctx, "l1", "Lewis", 2);
        AddDriver(ctx, "l1", "Ersatz", 3, reserve: true);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "  Boxenluder  ", "Max", "Lewis");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Teams", redirect.ActionName);
        Assert.Equal("l1", redirect.RouteValues!["leagueId"]);
        Assert.Equal("Team 'Boxenluder' gespeichert.", ctrl.TempData["AdminMessage"]);

        using var verify = ctx.NewContext();
        var team = await verify.Teams.SingleAsync(t => t.LeagueId == "l1");
        Assert.Equal("Boxenluder", team.Name);

        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        var lewisRow = await verify.DriverStandings.SingleAsync(s => s.RowId == lewis.RowId);
        Assert.Equal(team.Id, maxRow.TeamId);
        Assert.Equal("Boxenluder", maxRow.Team);
        Assert.Equal(team.Id, lewisRow.TeamId);
        Assert.Equal("Boxenluder", lewisRow.Team);
    }

    [Fact]
    public async Task SaveTeam_thirdDriver_rejectedAndNothingSaved()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var a = AddDriver(ctx, "l1", "A", 1);
        var b = AddDriver(ctx, "l1", "B", 2);
        var c = AddDriver(ctx, "l1", "C", 3);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "Team", "A", "B", "C");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Teams", redirect.ActionName);
        Assert.Equal("Ein Team besteht aus genau zwei Fahrern.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s =>
        {
            Assert.Null(s.TeamId);
            Assert.Equal("AltTeam", s.Team);
        });
    }

    [Fact]
    public async Task SaveTeam_duplicateDriverInSameForm_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        AddDriver(ctx, "l1", "Max", 1);
        AddDriver(ctx, "l1", "Lewis", 2);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "Team", "Max", " max ");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Ein Team braucht zwei verschiedene Fahrer. Bitte wähle zwei unterschiedliche Fahrer.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s => Assert.Null(s.TeamId));
    }

    [Fact]
    public async Task SaveTeam_driverAlreadyInOtherTeam_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var existing = new Team { LeagueId = "l1", Name = "Erstes Team" };
        ctx.Db.Teams.Add(existing);
        ctx.Db.SaveChanges();
        var max = AddDriver(ctx, "l1", "Max", 1);
        max.TeamId = existing.Id;
        max.Team = existing.Name;
        AddDriver(ctx, "l1", "Lewis", 2);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "Zweites Team", "Max", "Lewis");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Dieser Fahrer ist schon in einem Team: Max.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.Equal(1, await verify.Teams.CountAsync());
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.Equal(existing.Id, maxRow.TeamId);
        Assert.Equal("Erstes Team", maxRow.Team);
        var lewisRow = await verify.DriverStandings.SingleAsync(s => s.Driver == "Lewis");
        Assert.Null(lewisRow.TeamId);
    }

    [Fact]
    public async Task SaveTeam_unknownDriver_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        AddDriver(ctx, "l1", "Max", 1);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "Team", "Max", "Niemand");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Diesen Fahrer gibt es in dieser Liga nicht: Niemand.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s => Assert.Null(s.TeamId));
    }

    [Fact]
    public async Task SaveTeam_reserveDriver_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        AddDriver(ctx, "l1", "Max", 1);
        AddDriver(ctx, "l1", "Ersatz", 2, reserve: true);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "Team", "Max", "Ersatz");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Ersatzfahrer können keinem Team zugeordnet werden: Ersatz.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s => Assert.Null(s.TeamId));
    }

    [Fact]
    public async Task SaveTeam_emptyName_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        AddDriver(ctx, "l1", "Max", 1);
        AddDriver(ctx, "l1", "Lewis", 2);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "   ", "Max", "Lewis");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Bitte gib dem Team einen Namen.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s => Assert.Null(s.TeamId));
    }

    [Fact]
    public async Task SaveTeam_duplicateNameInSameLeague_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Teams.Add(new Team { LeagueId = "l1", Name = "Boxenluder" });
        AddDriver(ctx, "l1", "Max", 1);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, "  boxenluder ", "Max", null);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Ein Team mit diesem Namen gibt es in dieser Liga schon. Wähle einen anderen Namen.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.Equal(1, await verify.Teams.CountAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s => Assert.Null(s.TeamId));
    }

    [Fact]
    public async Task SaveTeam_nameLongerThan128_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        AddDriver(ctx, "l1", "Max", 1);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", null, new string('x', 129), "Max", null);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Der Teamname darf höchstens 128 Zeichen lang sein.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s => Assert.Null(s.TeamId));
    }

    [Fact]
    public async Task SaveTeam_renameToNameOfOtherTeam_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Teams.Add(new Team { LeagueId = "l1", Name = "Erstes" });
        var second = new Team { LeagueId = "l1", Name = "Zweites" };
        ctx.Db.Teams.Add(second);
        ctx.Db.SaveChanges();
        var max = AddDriver(ctx, "l1", "Max", 1);
        max.TeamId = second.Id;
        max.Team = second.Name;
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", second.Id, " erstes ", "Max", null);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Ein Team mit diesem Namen gibt es in dieser Liga schon. Wähle einen anderen Namen.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        var unchanged = await verify.Teams.SingleAsync(t => t.Id == second.Id);
        Assert.Equal("Zweites", unchanged.Name);
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.Equal("Zweites", maxRow.Team);
    }

    [Fact]
    public async Task SaveTeam_sameNameInOtherLeague_allowed()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        ctx.Db.Teams.Add(new Team { LeagueId = "l1", Name = "Boxenluder" });
        AddDriver(ctx, "l2", "Max", 1);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l2", null, "Boxenluder", "Max", null);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Team 'Boxenluder' gespeichert.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.Equal(2, await verify.Teams.CountAsync(t => t.Name == "Boxenluder"));
        var team = await verify.Teams.SingleAsync(t => t.LeagueId == "l2");
        var max = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "l2" && s.Driver == "Max");
        Assert.Equal(team.Id, max.TeamId);
    }

    [Fact]
    public async Task SaveTeam_missingTeam_returnsNotFoundMessage()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        AddDriver(ctx, "l1", "Max", 1);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", 999, "Neues Team", "Max", null);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Teams", redirect.ActionName);
        Assert.Equal("Das Team wurde nicht gefunden.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync());
        Assert.All(await verify.DriverStandings.ToListAsync(), s => Assert.Null(s.TeamId));
    }

    // ── Umbenennen / Fahrer entfernen ──────────────────────────────────────────

    [Fact]
    public async Task SaveTeam_rename_updatesTeamAndMemberText()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = new Team { LeagueId = "l1", Name = "Alt" };
        ctx.Db.Teams.Add(team);
        ctx.Db.SaveChanges();
        var max = AddDriver(ctx, "l1", "Max", 1);
        var lewis = AddDriver(ctx, "l1", "Lewis", 2);
        max.TeamId = team.Id;
        max.Team = "Alt";
        lewis.TeamId = team.Id;
        lewis.Team = "Alt";
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", team.Id, " Neu ", "Max", "Lewis");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Team 'Neu' gespeichert.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        var updated = await verify.Teams.SingleAsync(t => t.Id == team.Id);
        Assert.Equal("Neu", updated.Name);
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        var lewisRow = await verify.DriverStandings.SingleAsync(s => s.RowId == lewis.RowId);
        Assert.Equal(team.Id, maxRow.TeamId);
        Assert.Equal("Neu", maxRow.Team);
        Assert.Equal(team.Id, lewisRow.TeamId);
        Assert.Equal("Neu", lewisRow.Team);
    }

    [Fact]
    public async Task SaveTeam_removingDriver_clearsTeamIdAndText()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = new Team { LeagueId = "l1", Name = "Boxenluder" };
        ctx.Db.Teams.Add(team);
        ctx.Db.SaveChanges();
        var max = AddDriver(ctx, "l1", "Max", 1);
        var lewis = AddDriver(ctx, "l1", "Lewis", 2);
        max.TeamId = team.Id;
        max.Team = "Boxenluder";
        lewis.TeamId = team.Id;
        lewis.Team = "Boxenluder";
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveTeam("l1", team.Id, "Boxenluder", "Max", "");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Team 'Boxenluder' gespeichert.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        var lewisRow = await verify.DriverStandings.SingleAsync(s => s.RowId == lewis.RowId);
        Assert.Equal(team.Id, maxRow.TeamId);
        Assert.Equal("Boxenluder", maxRow.Team);
        Assert.Null(lewisRow.TeamId);
        Assert.Equal(string.Empty, lewisRow.Team);
    }

    // ── Löschen ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task DeleteTeam_withoutRaceTeamCars_deletesAndClearsMembers()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = new Team { LeagueId = "l1", Name = "Boxenluder" };
        ctx.Db.Teams.Add(team);
        ctx.Db.SaveChanges();
        var max = AddDriver(ctx, "l1", "Max", 1);
        max.TeamId = team.Id;
        max.Team = "Boxenluder";
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.DeleteTeam(team.Id, "l1");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Teams", redirect.ActionName);
        Assert.Equal("Team 'Boxenluder' gelöscht.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.False(await verify.Teams.AnyAsync(t => t.Id == team.Id));
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.Null(maxRow.TeamId);
        Assert.Equal(string.Empty, maxRow.Team);
    }

    [Fact]
    public async Task DeleteTeam_withRaceTeamCars_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = new Team { LeagueId = "l1", Name = "Boxenluder" };
        ctx.Db.Teams.Add(team);
        ctx.Db.SaveChanges();
        var max = AddDriver(ctx, "l1", "Max", 1);
        max.TeamId = team.Id;
        max.Team = "Boxenluder";
        var race = new RaceResult { LeagueId = "l1", Date = new DateTime(2026, 12, 1), Track = "Monza" };
        ctx.Db.RaceResults.Add(race);
        ctx.Db.SaveChanges();
        ctx.Db.RaceTeamCars.Add(new RaceTeamCar { RaceResultId = race.RowId, TeamId = team.Id, Car = "Mercedes" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.DeleteTeam(team.Id, "l1");

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Das Team kann nicht gelöscht werden, weil es schon in Rennen gefahren ist.", ctrl.TempData["AdminMessage"]);
        using var verify = ctx.NewContext();
        Assert.True(await verify.Teams.AnyAsync(t => t.Id == team.Id));
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.Equal(team.Id, maxRow.TeamId);
        Assert.Equal("Boxenluder", maxRow.Team);
        Assert.Equal(1, await verify.RaceTeamCars.CountAsync());
    }

    [Fact]
    public async Task DeleteTeam_missingTeam_returnsNotFoundMessage()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.DeleteTeam(999, "l1");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Teams", redirect.ActionName);
        Assert.Equal("Das Team wurde nicht gefunden.", ctrl.TempData["AdminMessage"]);
    }

    // ── GET Teams ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Teams_returnsLeagueWithTeamsAndStandings()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Teams.Add(new Team { LeagueId = "l1", Name = "Boxenluder" });
        AddDriver(ctx, "l1", "Max", 1);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.Teams("l1");

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("~/Views/Admin/Teams.cshtml", view.ViewName);
        var league = Assert.IsType<League>(view.Model);
        Assert.Equal("l1", league.Id);
        Assert.Single(league.Teams);
        Assert.Equal("Boxenluder", league.Teams[0].Name);
        Assert.Single(league.Standings);
        Assert.Equal("Max", league.Standings[0].Driver);
    }

    [Fact]
    public async Task Teams_missingLeague_returnsNotFound()
    {
        using var ctx = new SqliteTestContext();
        var ctrl = BuildController(ctx);

        var result = await ctrl.Teams("fehlt");

        Assert.IsType<NotFoundResult>(result);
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

    private sealed class NoopWebhook : IWebhookAutomationService
    {
        public Task FireAsync(string eventType, Dictionary<string, string> vars) => Task.CompletedTask;
        public Task<(bool Success, string? Error)> TestRuleAsync(int ruleId, Dictionary<string, string> vars, CancellationToken ct = default)
            => Task.FromResult((true, (string?)null));
    }

    private sealed class NoopStats : IStatsService
    {
        public Task RebuildLeagueStandingsAsync(string leagueId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RebuildAllLeagueStandingsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
