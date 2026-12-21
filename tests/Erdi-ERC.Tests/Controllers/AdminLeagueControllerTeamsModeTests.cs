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
/// Tests für den Team-Modus in den Fahrer-Aktionen des <see cref="AdminLeagueController"/>:
/// Sobald eine Liga Teams hat, wird das Freitext-Feld <see cref="DriverStanding.Team"/>
/// nicht mehr aus Formular/Import geschrieben — die Teams-Pflege ist der einzige Schreiber.
/// Alt-Ligen ohne Teams behalten das bisherige Freitext-Verhalten.
/// </summary>
public class AdminLeagueControllerTeamsModeTests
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

    private static Team SeedTeam(SqliteTestContext ctx, string leagueId, string name)
    {
        var team = new Team { LeagueId = leagueId, Name = name };
        ctx.Db.Teams.Add(team);
        ctx.Db.SaveChanges();
        return team;
    }

    // ── SaveAllStandings ────────────────────────────────────────────────────────

    [Fact]
    public async Task SaveAllStandings_teamLeague_ignoresSubmittedTeamAndKeepsAssignment()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = SeedTeam(ctx, "l1", "Boxenluder");
        var max = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Boxenluder", TeamId = team.Id, DriverNumber = 1 };
        var lewis = new DriverStanding { LeagueId = "l1", Position = 2, Driver = "Lewis", Team = "Boxenluder", TeamId = team.Id, DriverNumber = 2 };
        ctx.Db.DriverStandings.AddRange(max, lewis);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveAllStandings(
            leagueId: "l1",
            rowId: new[] { max.RowId.ToString(), lewis.RowId.ToString() },
            driver: new[] { "Max", "Lewis" },
            driverNumber: new[] { "1", "2" },
            team: new[] { "Ferrari", "Mercedes" },
            isReserveDriver: new[] { "false", "false" },
            reserveForDriver: new[] { "", "" },
            pointsAdjustment: new[] { "0", "0" },
            deleteRowIds: null);

        Assert.IsType<RedirectToActionResult>(result);
        using var verify = ctx.NewContext();
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        var lewisRow = await verify.DriverStandings.SingleAsync(s => s.RowId == lewis.RowId);
        Assert.Equal(team.Id, maxRow.TeamId);
        Assert.Equal("Boxenluder", maxRow.Team);
        Assert.Equal(team.Id, lewisRow.TeamId);
        Assert.Equal("Boxenluder", lewisRow.Team);
    }

    [Fact]
    public async Task SaveAllStandings_teamLeague_switchingToReserveClearsTeamIdAndTeam()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = SeedTeam(ctx, "l1", "Boxenluder");
        var max = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Boxenluder", TeamId = team.Id };
        var lewis = new DriverStanding { LeagueId = "l1", Position = 2, Driver = "Lewis", Team = "Boxenluder", TeamId = team.Id };
        ctx.Db.DriverStandings.AddRange(max, lewis);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.SaveAllStandings(
            leagueId: "l1",
            rowId: new[] { max.RowId.ToString(), lewis.RowId.ToString() },
            driver: new[] { "Max", "Lewis" },
            driverNumber: new[] { "", "" },
            team: new[] { "Boxenluder", "Boxenluder" },
            isReserveDriver: new[] { "true", "false" },
            reserveForDriver: new[] { "Lewis", "" },
            pointsAdjustment: new[] { "0", "0" },
            deleteRowIds: null);

        using var verify = ctx.NewContext();
        var maxRow = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.True(maxRow.IsReserveDriver);
        Assert.Null(maxRow.TeamId);
        Assert.Equal(string.Empty, maxRow.Team);
        var lewisRow = await verify.DriverStandings.SingleAsync(s => s.RowId == lewis.RowId);
        Assert.Equal(team.Id, lewisRow.TeamId);
        Assert.Equal("Boxenluder", lewisRow.Team);
    }

    [Fact]
    public async Task SaveAllStandings_legacyLeague_storesSubmittedTeamText()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Alt-Liga" });
        var max = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "McLaren", DriverNumber = 1 };
        ctx.Db.DriverStandings.Add(max);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.SaveAllStandings(
            leagueId: "l1",
            rowId: new[] { max.RowId.ToString() },
            driver: new[] { "Max" },
            driverNumber: new[] { "1" },
            team: new[] { "Ferrari" },
            isReserveDriver: new[] { "false" },
            reserveForDriver: new[] { "" },
            pointsAdjustment: new[] { "0" },
            deleteRowIds: null);

        using var verify = ctx.NewContext();
        var row = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.Equal("Ferrari", row.Team);
        Assert.Null(row.TeamId);
    }

    // ── SaveStanding ────────────────────────────────────────────────────────────

    [Fact]
    public async Task SaveStanding_teamLeague_ignoresTeamInputAndKeepsAssignment()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = SeedTeam(ctx, "l1", "Boxenluder");
        var max = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Boxenluder", TeamId = team.Id, DriverNumber = 1 };
        ctx.Db.DriverStandings.Add(max);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.SaveStanding(max.RowId, "l1", 1, "Max", "Ferrari", 1);

        Assert.IsType<RedirectToActionResult>(result);
        using var verify = ctx.NewContext();
        var row = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.Equal(team.Id, row.TeamId);
        Assert.Equal("Boxenluder", row.Team);
    }

    [Fact]
    public async Task SaveStanding_teamLeague_switchingToReserveClearsTeamIdAndTeam()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var team = SeedTeam(ctx, "l1", "Boxenluder");
        var max = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Boxenluder", TeamId = team.Id, DriverNumber = 1 };
        var lewis = new DriverStanding { LeagueId = "l1", Position = 2, Driver = "Lewis", Team = "Boxenluder", TeamId = team.Id, DriverNumber = 2 };
        ctx.Db.DriverStandings.AddRange(max, lewis);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.SaveStanding(max.RowId, "l1", 1, "Max", "Boxenluder", 1, isReserveDriver: true, reserveForDriver: "Lewis");

        using var verify = ctx.NewContext();
        var row = await verify.DriverStandings.SingleAsync(s => s.RowId == max.RowId);
        Assert.True(row.IsReserveDriver);
        Assert.Null(row.TeamId);
        Assert.Equal(string.Empty, row.Team);
    }

    // ── BulkAddStandings ────────────────────────────────────────────────────────

    [Fact]
    public async Task BulkAddStandings_teamLeague_ignoresImportedTeamNames()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        SeedTeam(ctx, "l1", "Boxenluder");

        var ctrl = BuildController(ctx);
        var result = await ctrl.BulkAddStandings("l1", "Max; 33; Ferrari\nLena; 16; NichtEinF1Team");

        Assert.IsType<RedirectToActionResult>(result);
        using var verify = ctx.NewContext();
        var rows = await verify.DriverStandings.Where(s => s.LeagueId == "l1").ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.Equal(string.Empty, r.Team);
            Assert.Null(r.TeamId);
        });
    }

    [Fact]
    public async Task BulkAddStandings_legacyLeague_keepsF1TeamFilter()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Alt-Liga" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.BulkAddStandings("l1", "Max; 33; Ferrari\nLena; 16; NichtEinF1Team");

        using var verify = ctx.NewContext();
        var rows = await verify.DriverStandings.Where(s => s.LeagueId == "l1").ToListAsync();
        Assert.Equal("Ferrari", rows.Single(r => r.Driver == "Max").Team);
        Assert.Equal(string.Empty, rows.Single(r => r.Driver == "Lena").Team);
        Assert.All(rows, r => Assert.Null(r.TeamId));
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
