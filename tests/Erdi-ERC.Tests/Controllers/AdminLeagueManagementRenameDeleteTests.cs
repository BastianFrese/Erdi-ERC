using System.Text.Json;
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
/// Tests für <see cref="AdminLeagueManagementController.RenameLeagueId"/> und
/// <see cref="AdminLeagueManagementController.DeleteLeague"/>: Umbenennen schreibt alle
/// Liga-Referenzen inkl. RaceUndo-Payload-JSON um, Löschen lehnt bei vorhandenen
/// Bewerbungen ab und räumt sonst alle abhängigen Zeilen sauber auf.
/// </summary>
public class AdminLeagueManagementRenameDeleteTests
{
    private static AdminLeagueManagementController BuildController(SqliteTestContext ctx)
    {
        var memCache = new MemoryCache(new MemoryCacheOptions());
        var staticCache = new StaticDataCache(ctx.Db, memCache);
        var ctrl = new AdminLeagueManagementController(
            ctx.Db,
            new NoopStats(),
            new NoopAudit(),
            staticCache,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<AdminLeagueManagementController>.Instance);
        var httpCtx = TestAuthHelper.CreateAdminContext("admin1", "Admin");
        TestAuthHelper.AttachContext(ctrl, httpCtx);
        ctrl.TempData = new TempDataDictionary(httpCtx, new NullTempDataProvider());
        return ctrl;
    }

    // ---- RenameLeagueId --------------------------------------------------------

    [Fact]
    public async Task RenameLeagueId_rewritesAllReferencesAndUndoPayload()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "alt", Name = "Alt-Liga" });
        ctx.Db.SaveChanges();

        ctx.Db.Applications.Add(new Application
        {
            Id = "app1",
            DiscordId = "d1",
            DiscordName = "User",
            GamerTag = "User#1",
            Platform = "PC",
            TargetLeagueId = "alt",
            Season = "2026",
            Role = "Stammfahrer"
        });
        ctx.Db.WaitlistEntries.Add(new WaitlistEntry
        {
            Id = "w1",
            DiscordId = "d1",
            DiscordName = "User",
            GamerTag = "User#1",
            Platform = "PC",
            LeagueId = "alt",
            Season = "2026",
            Position = 1
        });
        var award = new SeasonAward { Name = "Award", Season = "2026" };
        ctx.Db.SeasonAwards.Add(award);
        ctx.Db.SaveChanges();
        ctx.Db.SeasonAwardNominations.Add(new SeasonAwardNomination
        {
            AwardId = award.Id,
            LeagueId = "alt",
            Driver = "Max",
            DiscordId = "d1",
            DiscordName = "User"
        });
        ctx.Db.DotdVotes.Add(new DotdVote { LeagueId = "alt", LeagueName = "Alt-Liga", StartedAt = DateTime.UtcNow });
        ctx.Db.Teams.Add(new Team { LeagueId = "alt", Name = "Boxenluder" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "alt", Position = 1, Driver = "Max" });
        ctx.Db.RaceResults.Add(new RaceResult { LeagueId = "alt", Date = DateTime.UtcNow, Track = "Monza" });
        var weekend = new RaceWeekend { Track = "Monza" };
        ctx.Db.RaceWeekends.Add(weekend);
        ctx.Db.SaveChanges();
        ctx.Db.RaceWeekendLegs.Add(new RaceWeekendLeg { RaceWeekendId = weekend.Id, LeagueId = "alt", Date = DateTime.UtcNow });
        ctx.Db.LeaguePenalties.Add(new LeaguePenalty { LeagueId = "alt", Driver = "Max", Reason = "Test" });
        ctx.Db.DriverRoleHistories.Add(new DriverRoleHistory { LeagueId = "alt", Driver = "Max", NewRole = "Stammfahrer" });
        ctx.Db.CustomAchievements.Add(new CustomAchievement { LeagueId = "alt", Driver = "Max", Title = "Titel" });

        var payloadJson = JsonSerializer.Serialize(new RaceUndoPayload
        {
            Race = new RaceResultSnapshot { RowId = 7, LeagueId = "alt", Track = "Monza" }
        });
        ctx.Db.RaceUndoEntries.Add(new RaceUndoEntry
        {
            Actor = "admin1",
            LeagueId = "alt",
            OriginalRaceId = 7,
            PayloadJson = payloadJson
        });
        ctx.Db.SaveChanges();
        ctx.Db.ChangeTracker.Clear();

        var ctrl = BuildController(ctx);
        var result = await ctrl.RenameLeagueId("alt", "neu");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("neu", redirect.RouteValues!["id"]);

        using var verify = ctx.NewContext();
        Assert.False(await verify.Leagues.AnyAsync(l => l.Id == "alt"));
        Assert.True(await verify.Leagues.AnyAsync(l => l.Id == "neu"));

        Assert.False(await verify.Applications.AnyAsync(a => a.TargetLeagueId == "alt"));
        Assert.True(await verify.Applications.AnyAsync(a => a.Id == "app1" && a.TargetLeagueId == "neu"));
        Assert.False(await verify.WaitlistEntries.AnyAsync(w => w.LeagueId == "alt"));
        Assert.True(await verify.WaitlistEntries.AnyAsync(w => w.Id == "w1" && w.LeagueId == "neu"));
        Assert.False(await verify.SeasonAwardNominations.AnyAsync(n => n.LeagueId == "alt"));
        Assert.True(await verify.SeasonAwardNominations.AnyAsync(n => n.LeagueId == "neu"));
        Assert.False(await verify.DotdVotes.AnyAsync(v => v.LeagueId == "alt"));
        Assert.True(await verify.DotdVotes.AnyAsync(v => v.LeagueId == "neu"));
        Assert.False(await verify.Teams.AnyAsync(t => t.LeagueId == "alt"));
        Assert.True(await verify.Teams.AnyAsync(t => t.LeagueId == "neu" && t.Name == "Boxenluder"));
        Assert.False(await verify.DriverStandings.AnyAsync(s => s.LeagueId == "alt"));
        Assert.False(await verify.RaceResults.AnyAsync(r => r.LeagueId == "alt"));
        Assert.False(await verify.RaceWeekendLegs.AnyAsync(l => l.LeagueId == "alt"));
        Assert.False(await verify.LeaguePenalties.AnyAsync(p => p.LeagueId == "alt"));
        Assert.False(await verify.DriverRoleHistories.AnyAsync(h => h.LeagueId == "alt"));
        Assert.False(await verify.CustomAchievements.AnyAsync(a => a.LeagueId == "alt"));
        Assert.False(await verify.RaceUndoEntries.AnyAsync(x => x.LeagueId == "alt"));

        var undo = await verify.RaceUndoEntries.SingleAsync(x => x.LeagueId == "neu");
        var rewritten = JsonSerializer.Deserialize<RaceUndoPayload>(undo.PayloadJson);
        Assert.NotNull(rewritten);
        Assert.Equal("neu", rewritten!.Race.LeagueId);
    }

    // ---- DeleteLeague ----------------------------------------------------------

    [Fact]
    public async Task DeleteLeague_archivedWithApplication_refused()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "alt", Name = "Alt-Liga", IsArchived = true });
        ctx.Db.SaveChanges();
        ctx.Db.Applications.Add(new Application
        {
            Id = "app1",
            DiscordId = "d1",
            DiscordName = "User",
            GamerTag = "User#1",
            Platform = "PC",
            TargetLeagueId = "alt",
            Season = "2026",
            Role = "Stammfahrer"
        });
        ctx.Db.WaitlistEntries.Add(new WaitlistEntry
        {
            Id = "w1",
            DiscordId = "d1",
            DiscordName = "User",
            GamerTag = "User#1",
            Platform = "PC",
            LeagueId = "alt",
            Season = "2026",
            Position = 1
        });
        ctx.Db.SaveChanges();

        ctx.Db.ChangeTracker.Clear();

        var ctrl = BuildController(ctx);
        await ctrl.DeleteLeague("alt");

        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("Bewerbungen", msg!);

        using var verify = ctx.NewContext();
        Assert.True(await verify.Leagues.AnyAsync(l => l.Id == "alt"));
        Assert.True(await verify.Applications.AnyAsync(a => a.Id == "app1"));
        Assert.True(await verify.WaitlistEntries.AnyAsync(w => w.Id == "w1"));
    }

    [Fact]
    public async Task DeleteLeague_archivedWithDependents_deletesEverything()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "alt", Name = "Alt-Liga", IsArchived = true });
        ctx.Db.SaveChanges();

        ctx.Db.WaitlistEntries.Add(new WaitlistEntry
        {
            Id = "w1",
            DiscordId = "d1",
            DiscordName = "User",
            GamerTag = "User#1",
            Platform = "PC",
            LeagueId = "alt",
            Season = "2026",
            Position = 1
        });
        var award = new SeasonAward { Name = "Award", Season = "2026" };
        ctx.Db.SeasonAwards.Add(award);
        ctx.Db.SaveChanges();
        ctx.Db.SeasonAwardNominations.Add(new SeasonAwardNomination
        {
            AwardId = award.Id,
            LeagueId = "alt",
            Driver = "Max",
            DiscordId = "d1",
            DiscordName = "User"
        });
        ctx.Db.DotdVotes.Add(new DotdVote { LeagueId = "alt", LeagueName = "Alt-Liga", StartedAt = DateTime.UtcNow });
        var weekend = new RaceWeekend { Track = "Monza" };
        ctx.Db.RaceWeekends.Add(weekend);
        ctx.Db.SaveChanges();
        ctx.Db.RaceWeekendLegs.Add(new RaceWeekendLeg { RaceWeekendId = weekend.Id, LeagueId = "alt", Date = DateTime.UtcNow });
        ctx.Db.LeaguePenalties.Add(new LeaguePenalty { LeagueId = "alt", Driver = "Max", Reason = "Test" });
        ctx.Db.DriverRoleHistories.Add(new DriverRoleHistory { LeagueId = "alt", Driver = "Max", NewRole = "Stammfahrer" });
        ctx.Db.CustomAchievements.Add(new CustomAchievement { LeagueId = "alt", Driver = "Max", Title = "Titel" });
        ctx.Db.RaceUndoEntries.Add(new RaceUndoEntry
        {
            Actor = "admin1",
            LeagueId = "alt",
            OriginalRaceId = 7,
            PayloadJson = "{}"
        });
        ctx.Db.Teams.Add(new Team { LeagueId = "alt", Name = "Boxenluder" });
        ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "alt", Position = 1, Driver = "Max" });
        ctx.Db.RaceResults.Add(new RaceResult { LeagueId = "alt", Date = DateTime.UtcNow, Track = "Monza" });
        ctx.Db.SaveChanges();
        ctx.Db.ChangeTracker.Clear();

        var ctrl = BuildController(ctx);
        var result = await ctrl.DeleteLeague("alt");

        Assert.IsType<RedirectToActionResult>(result);
        var msg = ctrl.TempData["AdminMessage"] as string;
        Assert.NotNull(msg);
        Assert.Contains("gelöscht", msg!);

        using var verify = ctx.NewContext();
        Assert.False(await verify.Leagues.AnyAsync(l => l.Id == "alt"));
        Assert.False(await verify.WaitlistEntries.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.SeasonAwardNominations.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.DotdVotes.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.RaceWeekendLegs.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.LeaguePenalties.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.DriverRoleHistories.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.CustomAchievements.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.RaceUndoEntries.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.Teams.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.DriverStandings.AnyAsync(x => x.LeagueId == "alt"));
        Assert.False(await verify.RaceResults.AnyAsync(x => x.LeagueId == "alt"));
    }

    // ---- Helpers ---------------------------------------------------------------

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
