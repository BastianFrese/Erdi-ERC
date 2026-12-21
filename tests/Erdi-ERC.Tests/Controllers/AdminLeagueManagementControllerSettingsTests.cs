using System.Globalization;
using Erdi_ERC.Controllers;
using Erdi_ERC.Models;
using Erdi_ERC.Services;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Tests für die Liga-Einstellungen im <see cref="AdminLeagueManagementController"/>:
/// Checkbox/Hidden-Binding von <c>countsTowardOverall</c>, vollständiges Klonen der
/// Einstellungen und Cache-Invalidierung der Constructors-Gesamtwertung.
/// </summary>
public class AdminLeagueManagementControllerSettingsTests
{
    private static AdminLeagueManagementController BuildController(
        SqliteTestContext ctx,
        CountingStaticCache cache,
        string? contentRoot = null)
    {
        var ctrl = new AdminLeagueManagementController(
            ctx.Db,
            new NoopStats(),
            new NoopAudit(),
            cache,
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            NullLogger<AdminLeagueManagementController>.Instance);
        var httpCtx = TestAuthHelper.CreateAdminContext("admin1", "Admin");
        if (contentRoot is not null)
        {
            httpCtx.RequestServices = new StubServices(new StubWebHostEnvironment(contentRoot));
        }
        TestAuthHelper.AttachContext(ctrl, httpCtx);
        ctrl.TempData = new TempDataDictionary(httpCtx, new NullTempDataProvider());
        return ctrl;
    }

    /// <summary>
    /// Bindet einen bool-Action-Parameter exakt wie ASP.NET Core es beim Formular-Post tut
    /// (mehrere Werte unter demselben Namen → erster Wert gewinnt).
    /// </summary>
    private static bool BindBool(string field, params string[] values)
    {
        var httpContext = new DefaultHttpContext();
        var form = new FormCollection(new Dictionary<string, StringValues>
        {
            [field] = new StringValues(values)
        });
        var valueProvider = new FormValueProvider(BindingSource.Form, form, CultureInfo.InvariantCulture);
        var metadata = new EmptyModelMetadataProvider().GetMetadataForType(typeof(bool));
        var bindingContext = DefaultModelBindingContext.CreateBindingContext(
            new ActionContext(httpContext, new RouteData(), new ActionDescriptor()),
            valueProvider,
            metadata,
            bindingInfo: null,
            modelName: field);
        var binder = new SimpleTypeModelBinder(typeof(bool), NullLoggerFactory.Instance);
        binder.BindModelAsync(bindingContext).GetAwaiter().GetResult();
        Assert.True(bindingContext.Result.IsModelSet);
        return (bool)bindingContext.Result.Model!;
    }

    // ---- CountsTowardOverall Checkbox + Hidden --------------------------------------------

    [Fact]
    public async Task UpdateLeague_onlyHiddenFalse_setsCountsTowardOverallFalse()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga", CountsTowardOverall = true });
        ctx.Db.SaveChanges();

        var cache = new CountingStaticCache();
        var ctrl = BuildController(ctx, cache);
        var bound = BindBool("countsTowardOverall", "false");
        Assert.False(bound);

        await ctrl.UpdateLeague("l1", "Liga", null, countsTowardOverall: bound);

        using var verify = ctx.NewContext();
        var league = await verify.Leagues.SingleAsync(l => l.Id == "l1");
        Assert.False(league.CountsTowardOverall);
        Assert.True(cache.InvalidateOverallConstructorsCalls > 0);
    }

    [Fact]
    public async Task UpdateLeague_checkboxTrueThenHiddenFalse_keepsCountsTowardOverallTrue()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga", CountsTowardOverall = true });
        ctx.Db.SaveChanges();

        var cache = new CountingStaticCache();
        var ctrl = BuildController(ctx, cache);
        var bound = BindBool("countsTowardOverall", "true", "false");
        Assert.True(bound);

        await ctrl.UpdateLeague("l1", "Liga", null, countsTowardOverall: bound);

        using var verify = ctx.NewContext();
        var league = await verify.Leagues.SingleAsync(l => l.Id == "l1");
        Assert.True(league.CountsTowardOverall);
    }

    [Fact]
    public void EditLeagueView_placesHiddenFallbackDirectlyAfterCheckbox()
    {
        var viewPath = FindRepoFile("Erdi-ERC", "Views", "Admin", "EditLeague.cshtml");
        var content = File.ReadAllText(viewPath);

        var checkbox = content.IndexOf(
            "type=\"checkbox\" name=\"countsTowardOverall\"", StringComparison.Ordinal);
        var hidden = content.IndexOf(
            "<input type=\"hidden\" name=\"countsTowardOverall\" value=\"false\"", StringComparison.Ordinal);

        Assert.True(checkbox >= 0, "Checkbox countsTowardOverall fehlt in EditLeague.cshtml");
        Assert.True(hidden > checkbox, "Hidden-Fallback muss NACH der Checkbox stehen (erster Wert gewinnt)");

        var checkboxEnd = content.IndexOf("/>", checkbox, StringComparison.Ordinal) + 2;
        var between = content[checkboxEnd..hidden];
        Assert.True(string.IsNullOrWhiteSpace(between),
            $"Hidden-Fallback muss direkt nach der Checkbox stehen, dazwischen: '{between}'");
    }

    // ---- Klonen ---------------------------------------------------------------------------

    [Fact]
    public async Task CloneLeague_copiesAllSettings()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League
        {
            Id = "src",
            Name = "Quelle",
            Capacity = 24,
            DropWorstResults = 3,
            CurrentSeason = "2026",
            NextSeason = "2027",
            ApplicationsOpenForNextSeason = true,
            CountsTowardOverall = false,
            AcceptsApplications = false
        });
        ctx.Db.SaveChanges();

        var cache = new CountingStaticCache();
        var ctrl = BuildController(ctx, cache);
        await ctrl.CloneLeague("src", "Saison 2027", null);

        using var verify = ctx.NewContext();
        var clone = await verify.Leagues.SingleAsync(l => l.Id == "saison-2027");
        Assert.Equal(24, clone.Capacity);
        Assert.Equal(3, clone.DropWorstResults);
        Assert.Equal("2026", clone.CurrentSeason);
        Assert.Equal("2027", clone.NextSeason);
        Assert.True(clone.ApplicationsOpenForNextSeason);
        Assert.False(clone.CountsTowardOverall);
        Assert.False(clone.AcceptsApplications);
        Assert.True(cache.InvalidateOverallConstructorsCalls > 0);
    }

    // ---- Cache-Invalidierung ---------------------------------------------------------------

    [Fact]
    public async Task UnarchiveLeague_invalidatesOverallConstructorsCache()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga", IsArchived = true, ArchivedName = "Liga" });
        ctx.Db.SaveChanges();

        var tempRoot = Path.Combine(Path.GetTempPath(), "erdi-unarchive-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var cache = new CountingStaticCache();
            var ctrl = BuildController(ctx, cache, tempRoot);
            await ctrl.UnarchiveLeague("l1");

            Assert.Equal(1, cache.InvalidateOverallConstructorsCalls);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* Windows File-Handle */ }
        }
    }

    [Fact]
    public async Task ArchiveLeague_invalidatesOverallConstructorsCache()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga" });
        ctx.Db.SaveChanges();

        var tempRoot = Path.Combine(Path.GetTempPath(), "erdi-archive-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tempRoot, "data", "ewige"));
        try
        {
            var cache = new CountingStaticCache();
            var ctrl = BuildController(ctx, cache, tempRoot);
            await ctrl.ArchiveLeague("l1", null);

            Assert.Equal(1, cache.InvalidateOverallConstructorsCalls);
            using var verify = ctx.NewContext();
            Assert.True((await verify.Leagues.SingleAsync(l => l.Id == "l1")).IsArchived);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* Windows File-Handle */ }
        }
    }

    // ---- Helpers ---------------------------------------------------------------------------

    private static string FindRepoFile(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Datei nicht gefunden: " + string.Join('/', relativeParts));
    }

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

    private sealed class CountingStaticCache : IStaticDataCache
    {
        public int InvalidateOverallConstructorsCalls { get; private set; }

        public Task<IReadOnlyList<AchievementDefinition>> GetActiveAchievementDefinitionsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AchievementDefinition>>(Array.Empty<AchievementDefinition>());
        public Task<IReadOnlyList<League>> GetAllLeaguesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<League>>(Array.Empty<League>());
        public Task<IReadOnlyList<League>> GetApplicationLeaguesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<League>>(Array.Empty<League>());
        public void InvalidateAchievementDefinitions() { }
        public void InvalidateLeagues() { }
        public void InvalidateOverallConstructors() => InvalidateOverallConstructorsCalls++;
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
            ContentRootFileProvider = new PhysicalFileProvider(contentRoot);
            WebRootPath = contentRoot;
            WebRootFileProvider = ContentRootFileProvider;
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
