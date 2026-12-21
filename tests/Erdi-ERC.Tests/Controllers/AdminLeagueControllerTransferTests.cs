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
/// Tests für den Fahrer-Transfer zwischen Ligen: <see cref="AdminLeagueController.TransferStanding"/>
/// verschiebt eine DriverStanding-Zeile aus einer aktiven Liga in eine andere und schützt dabei
/// vor Doppelzeilen, Nummernkollisionen, archivierten Ligen und hängenden Ersatz-Bezügen.
/// </summary>
public class AdminLeagueControllerTransferTests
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

    // ── Transfer ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TransferStanding_movesRowAndResetsStats()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l2", Position = 1, Driver = "Bestehender", Team = "McLaren" });
        var row = new DriverStanding
        {
            LeagueId = "l1",
            Position = 1,
            Driver = "Max",
            Team = "Ferrari",
            DriverNumber = 33,
            Points = 40,
            Wins = 2,
            PointsAdjustment = 5
        };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.TransferStanding(row.RowId, "l2");

        Assert.IsType<RedirectToActionResult>(result);
        using var verify = ctx.NewContext();
        Assert.False(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "l1"));
        var moved = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "l2" && s.Driver == "Max");
        Assert.Equal("Ferrari", moved.Team);
        Assert.Equal(33, moved.DriverNumber);
        Assert.Equal(0m, moved.Points);
        Assert.Equal(0, moved.Wins);
        Assert.Equal(0m, moved.PointsAdjustment);
        Assert.Equal(2, moved.Position); // Ziel hatte 1 Fahrer → neuer Platz 2
    }

    [Fact]
    public async Task TransferStanding_fromTeamLeague_clearsTeamAndTeamId()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        var team = new Team { LeagueId = "l1", Name = "Boxenluder" };
        ctx.Db.Teams.Add(team);
        ctx.Db.SaveChanges();
        var row = new DriverStanding
        {
            LeagueId = "l1",
            Position = 1,
            Driver = "Max",
            Team = "Boxenluder",
            TeamId = team.Id
        };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l2");

        using var verify = ctx.NewContext();
        var moved = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "l2" && s.Driver == "Max");
        Assert.Null(moved.TeamId);
        Assert.Equal(string.Empty, moved.Team);
    }

    [Fact]
    public async Task TransferStanding_duplicateNameInTarget_aborts()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        var row = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Ferrari" };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l2", Position = 1, Driver = "max" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l2");

        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("bereits", msg!);
        using var verify = ctx.NewContext();
        Assert.True(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "l1" && s.Driver == "Max"));
        Assert.Equal(1, await verify.DriverStandings.CountAsync(s => s.LeagueId == "l2")); // nichts angelegt
    }

    [Fact]
    public async Task TransferStanding_numberTakenInTarget_movesWithoutNumber()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        var row = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Ferrari", DriverNumber = 33 };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l2", Position = 1, Driver = "Anderer", DriverNumber = 33 });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l2");

        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("Nummer", msg!);
        using var verify = ctx.NewContext();
        var moved = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "l2" && s.Driver == "Max");
        Assert.Null(moved.DriverNumber);
    }

    [Theory]
    [InlineData(true)]   // Quelle archiviert
    [InlineData(false)]  // Ziel archiviert
    public async Task TransferStanding_archivedLeague_rejected(bool archiveSource)
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1", IsArchived = archiveSource });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2", IsArchived = !archiveSource });
        var row = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max" };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l2");

        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("Archivierte", msg!);
        using var verify = ctx.NewContext();
        Assert.True(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "l1" && s.Driver == "Max"));
    }

    [Fact]
    public async Task TransferStanding_sameLeague_rejected()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        var row = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max" };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l1");

        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("identisch", msg!);
        using var verify = ctx.NewContext();
        Assert.True(await verify.DriverStandings.AnyAsync(s => s.RowId == row.RowId));
    }

    [Fact]
    public async Task TransferStanding_reserveLinkWithoutMainInTarget_isCleared()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        var row = new DriverStanding
        {
            LeagueId = "l1",
            Position = 1,
            Driver = "Ersatz",
            Team = "Ferrari",
            IsReserveDriver = true,
            ReserveForDriver = "Chef",
            ReserveStarts = 3,
            ReservePointsForMain = 12
        };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l2");

        using var verify = ctx.NewContext();
        var moved = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "l2" && s.Driver == "Ersatz");
        Assert.True(moved.IsReserveDriver);
        Assert.Null(moved.ReserveForDriver);
        Assert.Equal(0, moved.ReserveStarts);
        Assert.Equal(0m, moved.ReservePointsForMain);
    }

    [Fact]
    public async Task TransferStanding_mainDriverLeavesSourceReservesWithoutDanglingLink()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        var main = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Ferrari" };
        ctx.Db.DriverStandings.Add(main);
        ctx.Db.DriverStandings.Add(new DriverStanding
        {
            LeagueId = "l1",
            Position = 2,
            Driver = "Ersatz",
            IsReserveDriver = true,
            ReserveForDriver = "Max"
        });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(main.RowId, "l2");

        using var verify = ctx.NewContext();
        var reserve = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "l1" && s.Driver == "Ersatz");
        Assert.Null(reserve.ReserveForDriver); // kein hängender Verweis in der Quell-Liga
        Assert.True(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "l2" && s.Driver == "Max"));
    }

    [Fact]
    public async Task TransferStanding_missingRow_reportsMessage()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.TransferStanding(9999, "l2");

        Assert.IsType<RedirectToActionResult>(result);
        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("nicht gefunden", msg!);
    }

    [Fact]
    public async Task TransferStanding_targetAtCapacity_rejectsMainDriver()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2", Capacity = 2 });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l2", Position = 1, Driver = "A" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l2", Position = 2, Driver = "B" });
        var row = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Ferrari" };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.TransferStanding(row.RowId, "l2");

        Assert.IsType<RedirectToActionResult>(result);
        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("voll", msg!);
        using var verify = ctx.NewContext();
        Assert.True(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "l1" && s.Driver == "Max"));
        Assert.Equal(2, await verify.DriverStandings.CountAsync(s => s.LeagueId == "l2"));
    }

    [Fact]
    public async Task TransferStanding_targetAtCapacity_allowsReserveDriver()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2", Capacity = 1 });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l2", Position = 1, Driver = "A" });
        var row = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Ersatz", IsReserveDriver = true };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l2");

        using var verify = ctx.NewContext();
        Assert.True(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "l2" && s.Driver == "Ersatz" && s.IsReserveDriver));
        Assert.False(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "l1"));
    }

    [Fact]
    public async Task TransferStanding_legacyToTeamLeague_clearsTeamText()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
        ctx.Db.Teams.Add(new Team { LeagueId = "l2", Name = "Ziel-Team" });
        var row = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Max", Team = "Ferrari" };
        ctx.Db.DriverStandings.Add(row);
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        await ctrl.TransferStanding(row.RowId, "l2");

        using var verify = ctx.NewContext();
        var moved = await verify.DriverStandings.SingleAsync(s => s.LeagueId == "l2" && s.Driver == "Max");
        Assert.Equal(string.Empty, moved.Team);
        Assert.Null(moved.TeamId);
    }

    // ── Übersichtsseite ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Transfers_listsOnlyActiveLeaguesOrdered()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Zweite", SortOrder = 2 });
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Erste", SortOrder = 1 });
        ctx.Db.Leagues.Add(new League { Id = "alt", Name = "Alt", IsArchived = true });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Position = 2, Driver = "Stamm", Team = "Ferrari" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l1", Position = 1, Driver = "Ersatz", IsReserveDriver = true });
        ctx.Db.SaveChanges();

        var ctrl = BuildController(ctx);
        var result = await ctrl.Transfers();

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("~/Views/Admin/LeagueTransfers.cshtml", view.ViewName);
        var leagues = Assert.IsAssignableFrom<List<League>>(view.Model);
        Assert.Equal(new[] { "l1", "l2" }, leagues.Select(l => l.Id).ToArray());
        Assert.Equal(new[] { "Stamm", "Ersatz" }, leagues[0].Standings.Select(s => s.Driver).ToArray());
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
