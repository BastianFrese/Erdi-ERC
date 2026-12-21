using ClosedXML.Excel;
using Erdi_ERC.Controllers;
using Erdi_ERC.Models;
using Erdi_ERC.Services;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Ewige-Liste-Aufräumen im <see cref="AdminLeagueManagementController"/>:
/// Unarchive entfernt die Archiv-Snapshot-Sheets, ClearLeagueData entfernt Teams,
/// und alle mutierenden Aktionen leeren den Ewige-Liste-Cache.
/// </summary>
public class AdminLeagueManagementEwigeTests
{
    private static AdminLeagueManagementController BuildController(
        SqliteTestContext ctx,
        string contentRoot,
        IMemoryCache? memoryCache = null)
    {
        var staticCache = new StaticDataCache(ctx.Db, new MemoryCache(new MemoryCacheOptions()));
        var ctrl = new AdminLeagueManagementController(
            ctx.Db,
            new NoopStats(),
            new NoopAudit(),
            staticCache,
            memoryCache ?? new MemoryCache(new MemoryCacheOptions()),
            NullLogger<AdminLeagueManagementController>.Instance);
        var httpCtx = TestAuthHelper.CreateAdminContext("admin1", "Admin");
        httpCtx.RequestServices = new StubServices(new StubWebHostEnvironment(contentRoot));
        TestAuthHelper.AttachContext(ctrl, httpCtx);
        ctrl.TempData = new TempDataDictionary(httpCtx, new NullTempDataProvider());
        return ctrl;
    }

    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "erdi-ewige-test-" + Guid.NewGuid().ToString("N"));

    private static string WriteWorkbookWithSheets(string root, params string[] sheetNames)
    {
        var path = Path.Combine(root, "data", "ewige", "active.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var wb = new XLWorkbook();
        foreach (var name in sheetNames)
        {
            wb.Worksheets.Add(name);
        }
        wb.SaveAs(path);
        return path;
    }

    private static void DeleteTempRoot(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch { /* Windows File-Handle */ }
    }

    [Fact]
    public async Task UnarchiveLeague_removesArchivedSnapshotSheets()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League
        {
            Id = "l1",
            Name = "Alt",
            IsArchived = true,
            ArchivedName = "Alt",
            ArchivedAt = DateTime.UtcNow
        });
        ctx.Db.SaveChanges();

        var root = NewTempRoot();
        try
        {
            var path = WriteWorkbookWithSheets(root, "Alt - Fahrer", "Alt - Teams", "Andere - Fahrer");

            var ctrl = BuildController(ctx, root);
            await ctrl.UnarchiveLeague("l1");

            using var wb = new XLWorkbook(path);
            Assert.DoesNotContain(wb.Worksheets, w => w.Name == "Alt - Fahrer");
            Assert.DoesNotContain(wb.Worksheets, w => w.Name == "Alt - Teams");
            Assert.Contains(wb.Worksheets, w => w.Name == "Andere - Fahrer");

            using var verify = ctx.NewContext();
            var league = await verify.Leagues.SingleAsync(l => l.Id == "l1");
            Assert.False(league.IsArchived);
            Assert.Null(league.ArchivedName);
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task UnarchiveLeague_sameNameLiveLeague_removesSnapshotSheetsWithoutDuplication()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.AddRange(
            new League { Id = "live", Name = "Alt" },
            new League { Id = "arch", Name = "Alt", IsArchived = true, ArchivedName = "Alt", ArchivedAt = DateTime.UtcNow });
        ctx.Db.SaveChanges();

        var root = NewTempRoot();
        try
        {
            var path = WriteWorkbookWithSheets(root, "Alt - Fahrer", "Alt - Teams");

            var ctrl = BuildController(ctx, root);
            await ctrl.UnarchiveLeague("arch");

            // Nur der Snapshot war drin → die leere Mappe (ClosedXML braucht ≥1 Blatt) wird entfernt.
            Assert.False(File.Exists(path));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task ClearLeagueData_removesTeams()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga" });
        ctx.Db.Teams.Add(new Team { LeagueId = "l1", Name = "Boxenluder" });
        ctx.Db.SaveChanges();

        var root = NewTempRoot();
        try
        {
            var ctrl = BuildController(ctx, root);
            await ctrl.ClearLeagueData("l1");

            using var verify = ctx.NewContext();
            Assert.False(await verify.Teams.AnyAsync(t => t.LeagueId == "l1"));
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    [Theory]
    [InlineData("ArchiveLeague")]
    [InlineData("UnarchiveLeague")]
    [InlineData("ClearLeagueData")]
    [InlineData("DeleteLeague")]
    [InlineData("RenameLeagueId")]
    public async Task LeagueMutations_removeEwigeListeCacheEntry(string action)
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League
        {
            Id = "l1",
            Name = "Liga",
            IsArchived = action == "UnarchiveLeague",
            ArchivedName = action == "UnarchiveLeague" ? "Liga" : null,
            ArchivedAt = action == "UnarchiveLeague" ? DateTime.UtcNow : null
        });
        ctx.Db.SaveChanges();

        var root = NewTempRoot();
        try
        {
            var memoryCache = new MemoryCache(new MemoryCacheOptions());
            memoryCache.Set(StatsController.EwigeListeCacheKey, "stale");
            var ctrl = BuildController(ctx, root, memoryCache);

            switch (action)
            {
                case "ArchiveLeague":
                    await ctrl.ArchiveLeague("l1", "Liga");
                    break;
                case "UnarchiveLeague":
                    await ctrl.UnarchiveLeague("l1");
                    break;
                case "ClearLeagueData":
                    await ctrl.ClearLeagueData("l1");
                    break;
                case "DeleteLeague":
                    await ctrl.DeleteLeague("l1");
                    break;
                case "RenameLeagueId":
                    await ctrl.RenameLeagueId("l1", "l2");
                    break;
            }

            Assert.False(memoryCache.TryGetValue(StatsController.EwigeListeCacheKey, out _));
        }
        finally
        {
            DeleteTempRoot(root);
        }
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

    private sealed class StubServices : IServiceProvider
    {
        private readonly IWebHostEnvironment _env;
        public StubServices(IWebHostEnvironment env) => _env = env;
        public object? GetService(Type serviceType) => serviceType == typeof(IWebHostEnvironment) ? _env : null;
    }

    private sealed class StubWebHostEnvironment : IWebHostEnvironment
    {
        public StubWebHostEnvironment(string contentRoot)
        {
            ContentRootPath = contentRoot;
            ContentRootFileProvider = new NullFileProvider();
            WebRootPath = contentRoot;
            WebRootFileProvider = new NullFileProvider();
            ApplicationName = "Erdi-ERC.Tests";
            EnvironmentName = "Testing";
        }
        public string ApplicationName { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; }
        public string ContentRootPath { get; set; }
        public string EnvironmentName { get; set; }
        public string WebRootPath { get; set; }
        public IFileProvider WebRootFileProvider { get; set; }
    }
}
