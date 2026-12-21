using Erdi_ERC.Controllers;
using Erdi_ERC.Data;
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
using Harness = Erdi_ERC.Tests.Infrastructure.AdminCommunityTestHarness;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Ersatzfahrer-Zuordnung beim Sammel-Speichern: Das Formular postet pro Zeile genau einen
/// reserveForDriver-Wert in DOM-Reihenfolge (Hidden-Fallback bei deaktiviertem Select),
/// damit die Arrays nicht gegen driver[]/rowId[] verrutschen.
/// </summary>
public class AdminLeagueControllerSaveAllStandingsReserveTests
{
    private static AdminLeagueController BuildController(AppDbContext db)
    {
        var cache = new StaticDataCache(db, new MemoryCache(new MemoryCacheOptions()));
        var profileService = new DriverProfileService(db, OptionsFactory.Create(new DriverMatchingOptions()));
        var ctrl = new AdminLeagueController(
            db,
            new Harness.NoopAudit(),
            profileService,
            new Harness.NoopWebhook(),
            new Harness.NoopStats(),
            cache);
        ctrl.TempData = new TempDataDictionary(new DefaultHttpContext(), new Harness.NullTempDataProvider());
        TestAuthHelper.AttachContext(ctrl, TestAuthHelper.CreateAdminContext("admin1", "AdminUser"));
        return ctrl;
    }

    private static SqliteTestContext SeedLeague()
    {
        var ctx = new SqliteTestContext();
        ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
        ctx.Db.SaveChanges();
        return ctx;
    }

    [Fact]
    public async Task SaveAllStandings_nonReserveRowFirst_doesNotShiftReserveAssignment()
    {
        using var ctx = SeedLeague();
        var main = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "MainA", DriverNumber = 1 };
        var reserve = new DriverStanding { LeagueId = "l1", Position = 2, Driver = "ResiB", DriverNumber = 2, IsReserveDriver = true };
        ctx.Db.DriverStandings.AddRange(main, reserve);
        ctx.Db.SaveChanges();

        using var ctrlDb = ctx.NewContext();
        var ctrl = BuildController(ctrlDb);
        // Form-förmige Arrays: Hauptfahrer-Zeile zuerst (leerer Wert), Reserve-Zeile danach.
        var result = await ctrl.SaveAllStandings(
            leagueId: "l1",
            rowId: new[] { main.RowId.ToString(), reserve.RowId.ToString() },
            driver: new[] { "MainA", "ResiB" },
            driverNumber: new[] { "1", "2" },
            team: new[] { "", "" },
            isReserveDriver: new[] { "false", "true" },
            reserveForDriver: new[] { "", "MainA" },
            pointsAdjustment: new[] { "0", "0" },
            deleteRowIds: null);

        Assert.IsType<RedirectToActionResult>(result);

        using var verify = ctx.NewContext();
        var mainRow = await verify.DriverStandings.AsNoTracking().SingleAsync(s => s.RowId == main.RowId);
        var reserveRow = await verify.DriverStandings.AsNoTracking().SingleAsync(s => s.RowId == reserve.RowId);
        Assert.False(mainRow.IsReserveDriver);
        Assert.Null(mainRow.ReserveForDriver);
        Assert.True(reserveRow.IsReserveDriver);
        Assert.Equal("MainA", reserveRow.ReserveForDriver);
    }

    [Fact]
    public async Task SaveAllStandings_newReserveRowAtZero_keepsBothReserveAssignments()
    {
        using var ctx = SeedLeague();
        var existing = new DriverStanding { LeagueId = "l1", Position = 1, Driver = "AltReserve", DriverNumber = 1, IsReserveDriver = true, ReserveForDriver = "MainB" };
        ctx.Db.DriverStandings.Add(existing);
        ctx.Db.SaveChanges();

        using var ctrlDb = ctx.NewContext();
        var ctrl = BuildController(ctrlDb);
        // Neue Zeile (rowId 0) steht als erste Zeile im Formular, danach die bestehende Reserve-Zeile.
        var result = await ctrl.SaveAllStandings(
            leagueId: "l1",
            rowId: new[] { "0", existing.RowId.ToString() },
            driver: new[] { "NeuReserve", "AltReserve" },
            driverNumber: new[] { "2", "1" },
            team: new[] { "", "" },
            isReserveDriver: new[] { "true", "true" },
            reserveForDriver: new[] { "MainA", "MainB" },
            pointsAdjustment: new[] { "0", "0" },
            deleteRowIds: null);

        Assert.IsType<RedirectToActionResult>(result);

        using var verify = ctx.NewContext();
        var rows = await verify.DriverStandings.AsNoTracking().Where(s => s.LeagueId == "l1").ToListAsync();
        Assert.Equal(2, rows.Count);
        var neu = rows.Single(r => r.Driver == "NeuReserve");
        var alt = rows.Single(r => r.Driver == "AltReserve");
        Assert.True(neu.IsReserveDriver);
        Assert.Equal("MainA", neu.ReserveForDriver);
        Assert.True(alt.IsReserveDriver);
        Assert.Equal("MainB", alt.ReserveForDriver);
    }

    [Fact]
    public void EditLeagueView_reserveForDriverSelects_haveHiddenFallbackForEveryRow()
    {
        var viewPath = FindRepoFile("Erdi-ERC", "Views", "Admin", "EditLeague.cshtml");
        var content = File.ReadAllText(viewPath);

        var newFallback = content.IndexOf(
            "<input type=\"hidden\" name=\"reserveForDriver\" value=\"\" data-reserve-fallback-for=\"reserve-for-new\"",
            StringComparison.Ordinal);
        var newSelect = content.IndexOf(
            "id=\"reserve-for-new\" name=\"reserveForDriver\" disabled",
            StringComparison.Ordinal);
        Assert.True(newFallback >= 0, "Hidden-Fallback für die neue Fahrer-Zeile fehlt");
        Assert.True(newSelect > newFallback, "Hidden-Fallback muss VOR dem Select stehen (gleiche Indexposition)");

        var rowFallback = content.IndexOf(
            "data-reserve-fallback-for=\"@rfId\"",
            StringComparison.Ordinal);
        var rowSelect = content.IndexOf(
            "id=\"@rfId\" name=\"reserveForDriver\"",
            StringComparison.Ordinal);
        Assert.True(rowFallback >= 0, "Hidden-Fallback für bestehende Zeilen fehlt");
        Assert.True(rowSelect > rowFallback, "Hidden-Fallback muss VOR dem Select stehen (gleiche Indexposition)");

        Assert.Contains("fallback.disabled = isReserve;", content);
    }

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
}
