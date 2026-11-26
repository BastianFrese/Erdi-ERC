# Fahrer-Transfers zwischen Ligen — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Eine Admin-Seite, auf der alle aktiven Ligen nebeneinander stehen und jeder Fahrer per Auswahl in eine andere aktive Liga verschoben werden kann — ohne Doppelzeilen, ohne verlorene Team-/Nummern-Daten, mit Audit-Eintrag.

**Architecture:** Zwei neue Actions im bestehenden `AdminLeagueController`: `Transfers()` (GET, lädt alle aktiven Ligen mit ihren Standings) und `TransferStanding(rowId, targetLeagueId)` (POST, verschiebt eine `DriverStanding`-Zeile per Löschen + Anlegen in einem `SaveChanges`). Keine Schema-Migration, kein neues Paket; die View nutzt vorhandene Admin-CSS-Klassen und legt ihre wenigen Grid-Regeln inline in `@section Styles` ab.

**Tech Stack:** ASP.NET Core MVC (`net10.0`), EF Core, Razor, xUnit + `SqliteTestContext`.

**Spec:** `Docs/superpowers/specs/2026-11-26-fahrer-transfers-design.md`

## Global Constraints

- Ziel-Framework `net10.0`; **keine neuen NuGet-Pakete**.
- **Keine DB-Migration** — `DriverStanding` deckt den Transfer ab.
- UI-Texte und Code-Kommentare auf Deutsch.
- **Keine neuen CSS-Dateien** unter `wwwroot/css` — der Test `DesignContractTests.Jede_Css_Partial_Steht_Im_Bundle` bricht sonst. Layout-Regeln der neuen Seite stehen in `@section Styles` der View.
- Bestehende Admin-CSS-Klassen wiederverwenden (`adm-panel`, `adm-panel__head`, `adm-panel__body`, `btn btn-sm …`), keine neuen Design-Tokens.
- Berechtigung: `Admin.League.Standings` (nicht nur `Admin.League`, das auch Races-Admins einschließt).
- Nach jedem Verschieben Tabelle des Ziel- **und** der Quell-Liga über `RecalculateAsync(leagueId)` neu berechnen.
- Test-Befehl: `dotnet test tests/Erdi-ERC.Tests/Erdi-ERC.Tests.csproj`.
- Commit-Format: `feat: …`, `test: …`, `docs: …` mit deutscher Beschreibung.

## Review Focus

Diese Fälle sind in der Spec nur als Regel genannt und müssen durch Tests gepinnt werden:

1. **Seite ist veraltet, Zeile existiert nicht mehr** (RowId zeigt ins Leere) → klare Meldung, kein Absturz (Task 1).
2. **Fahrer steht im Ziel schon drin** (auch in anderer Groß-/Kleinschreibung) → Abbruch, **nichts** wird verändert (Task 1).
3. **Fahrernummer im Ziel vergeben** → Verschieben klappt trotzdem, aber **ohne Nummer**, mit Hinweis (Task 1).
4. **Archivierte Liga** als Quelle oder Ziel → abgelehnt, keine Änderung (Task 1).
5. **Ersatzfahrer mit `ReserveForDriver` auf einen Namen, den es im Ziel nicht gibt** → Bezug wird geleert, sonst zeigt das Ziel einen hängenden Verweis (Task 1).

---

### Task 1: `TransferStanding`-Endpunkt

**Files:**
- Create: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTransferTests.cs`
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (neue Action am Ende der Standings-Sektion, z. B. nach `DeleteStanding`, Zeile ~357)

**Interfaces:**
- Consumes: vorhandene Felder von `IStatsService.RebuildLeagueStandingsAsync(string leagueId, CancellationToken)`, `IAdminAuditService.LogAndSaveAsync(string action, string entityType, string entityId, string details)`, `AppDbContext.DriverStandings`, `AppDbContext.Leagues`.
- Produces: `public async Task<IActionResult> TransferStanding(int rowId, string targetLeagueId)` in `AdminLeagueController` — leitet bei jedem Ausgang auf `RedirectToAction(nameof(Transfers))` um und setzt `TempData["AdminMessage"]`.

- [ ] **Step 1: Testdatei mit Harness anlegen**

Datei `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTransferTests.cs`. Der Harness ist aus `AdminLeagueControllerRenameTests` übernommen (gleiche Konstruktion von `DriverProfileService` und `StaticDataCache`):

```csharp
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

    // ── Null-Implementierungen (wie AdminLeagueControllerRenameTests) ────────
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
```

- [ ] **Step 2: Die sechs Verhaltens-Tests schreiben**

In dieselbe Klasse einfügen. Jeder Test prüft **den persistierten Zustand** über `ctx.NewContext()`, nicht nur `TempData`.

```csharp
[Fact]
public async Task TransferStanding_movesRowAndResetsStats()
{
    using var ctx = new SqliteTestContext();
    ctx.Db.Leagues.Add(new League { Id = "l1", Name = "Liga 1" });
    ctx.Db.Leagues.Add(new League { Id = "l2", Name = "Liga 2" });
    ctx.Db.DriverStandings.Add(new DriverStanding { LeagueId = "l2", Position = 1, Driver = "Bestehender", Team = "McLaren" });
    var row = new DriverStanding
    {
        LeagueId = "l1", Position = 1, Driver = "Max", Team = "Ferrari",
        DriverNumber = 33, Points = 40, Wins = 2, PointsAdjustment = 5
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
    Assert.Equal(2, await verify.DriverStandings.CountAsync(s => s.LeagueId == "l2")); // nichts angelegt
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
    Assert.Contains("archiviert", msg!);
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
        LeagueId = "l1", Position = 1, Driver = "Ersatz", Team = "Ferrari",
        IsReserveDriver = true, ReserveForDriver = "Chef", ReserveStarts = 3, ReservePointsForMain = 12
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
```

- [ ] **Step 3: Tests laufen lassen — müssen fehlschlagen**

Run: `dotnet test tests/Erdi-ERC.Tests/Erdi-ERC.Tests.csproj --filter FullyQualifiedName~AdminLeagueControllerTransferTests`
Expected: Compile-Fehler `'AdminLeagueController' does not contain a definition for 'TransferStanding'`.

- [ ] **Step 4: `TransferStanding` implementieren**

In `Erdi-ERC/Controllers/AdminLeagueController.cs`, direkt nach `DeleteStanding`:

```csharp
// ---- Fahrer-Transfer: Zeile aus einer aktiven Liga in eine andere aktive Liga verschieben ----
[HttpPost, ValidateAntiForgeryToken]
[Authorize(Policy = "Admin.League.Standings")]
public async Task<IActionResult> TransferStanding(int rowId, string targetLeagueId)
{
    var row = await _db.DriverStandings.AsTracking().FirstOrDefaultAsync(s => s.RowId == rowId);
    if (row is null)
    {
        TempData["AdminMessage"] = "Fahrer-Zeile nicht gefunden — bitte Seite neu laden.";
        return RedirectToAction(nameof(Transfers));
    }

    var sourceLeagueId = row.LeagueId;
    var source = await _db.Leagues.AsNoTracking().FirstOrDefaultAsync(l => l.Id == sourceLeagueId);
    var target = await _db.Leagues.AsNoTracking()
        .FirstOrDefaultAsync(l => l.Id == (targetLeagueId ?? string.Empty));

    if (source is null || target is null)
    {
        TempData["AdminMessage"] = "Quell- oder Ziel-Liga nicht gefunden.";
        return RedirectToAction(nameof(Transfers));
    }
    if (source.Id == target.Id)
    {
        TempData["AdminMessage"] = "Quell- und Ziel-Liga sind identisch.";
        return RedirectToAction(nameof(Transfers));
    }
    if (source.IsArchived || target.IsArchived)
    {
        TempData["AdminMessage"] = "Archivierte Ligen können keine Fahrer abgeben oder aufnehmen.";
        return RedirectToAction(nameof(Transfers));
    }

    var name = (row.Driver ?? string.Empty).Trim();
    if (string.IsNullOrWhiteSpace(name))
    {
        TempData["AdminMessage"] = "Die Fahrer-Zeile hat keinen Namen.";
        return RedirectToAction(nameof(Transfers));
    }
    var nameLower = name.ToLowerInvariant();

    // Doppelter Fahrer im Ziel = Identitätskonflikt → harter Abbruch.
    var duplicate = await _db.DriverStandings.AnyAsync(s =>
        s.LeagueId == target.Id && s.Driver != null && s.Driver.Trim().ToLower() == nameLower);
    if (duplicate)
    {
        TempData["AdminMessage"] = $"'{name}' steht in '{target.Name}' bereits im Roster — nichts verschoben.";
        return RedirectToAction(nameof(Transfers));
    }

    // Belegte Nummer = Kosmetik → verschieben, aber ohne Nummer.
    int? numberToUse = row.DriverNumber;
    if (numberToUse.HasValue && await _db.DriverStandings.AnyAsync(s =>
            s.LeagueId == target.Id && s.DriverNumber == numberToUse.Value))
    {
        numberToUse = null;
    }

    // Ersatz-Bezug nur übernehmen, wenn der Stammfahrer im Ziel existiert.
    string? reserveFor = null;
    if (row.IsReserveDriver && !string.IsNullOrWhiteSpace(row.ReserveForDriver))
    {
        var reserveLower = row.ReserveForDriver.Trim().ToLowerInvariant();
        var mainExists = await _db.DriverStandings.AnyAsync(s =>
            s.LeagueId == target.Id && !s.IsReserveDriver
            && s.Driver != null && s.Driver.Trim().ToLower() == reserveLower);
        if (mainExists) reserveFor = row.ReserveForDriver.Trim();
    }

    var nextPosition = await _db.DriverStandings.CountAsync(s => s.LeagueId == target.Id) + 1;

    _db.DriverStandings.Add(new DriverStanding
    {
        LeagueId = target.Id,
        Position = nextPosition,
        Driver = name,
        Team = row.Team ?? string.Empty,
        DriverNumber = numberToUse,
        Points = 0,
        Wins = 0,
        PointsAdjustment = 0,
        IsReserveDriver = row.IsReserveDriver,
        ReserveForDriver = reserveFor,
        ReserveStarts = 0,
        ReservePointsForMain = 0
    });
    _db.DriverStandings.Remove(row);
    await _db.SaveChangesAsync();

    await RecalculateAsync(target.Id);
    await RecalculateAsync(source.Id);

    await _audit.LogAndSaveAsync("TransferStanding", "DriverStanding", rowId.ToString(),
        $"Von={source.Id}, Nach={target.Id}, Fahrer={name}, Nummer={numberToUse?.ToString() ?? "-"}, Ersatz={row.IsReserveDriver}");

    var msg = $"'{name}' von '{source.Name}' nach '{target.Name}' verschoben.";
    if (row.DriverNumber.HasValue && numberToUse is null)
        msg += $" Die Nummer {row.DriverNumber} war im Ziel vergeben — ohne Nummer übernommen.";
    if (row.IsReserveDriver && !string.IsNullOrWhiteSpace(row.ReserveForDriver) && reserveFor is null)
        msg += $" Der Ersatz-Bezug auf '{row.ReserveForDriver}' existiert im Ziel nicht — entfernt.";
    TempData["AdminMessage"] = msg;

    return RedirectToAction(nameof(Transfers));
}
```

- [ ] **Step 5: Tests laufen lassen — müssen grün sein**

Run: `dotnet test tests/Erdi-ERC.Tests/Erdi-ERC.Tests.csproj --filter FullyQualifiedName~AdminLeagueControllerTransferTests`
Expected: 8 Testfälle bestanden (6 Fakten + eine Theory mit 2 Fällen).

- [ ] **Step 6: Commit**

```bash
git add Erdi-ERC/Controllers/AdminLeagueController.cs tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTransferTests.cs
git commit -m "feat: Fahrer-Transfer zwischen Ligen (Endpunkt)"
```

---

### Task 2: Transfer-Seite, View und Navigation

**Files:**
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (GET-Action)
- Create: `Erdi-ERC/Views/Admin/LeagueTransfers.cshtml`
- Modify: `Erdi-ERC/Views/Admin/_AdminLayout.cshtml` (~Zeile 117, im Block `@if (canLeague)`)
- Modify: `Erdi-ERC/Views/Admin/EditLeague.cshtml` (Aktions-Panel, nach dem „Fahrer manuell registrieren"-Link)
- Create: `Docs/Features/fahrer-transfers.md`
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTransferTests.cs` (ergänzen)

**Interfaces:**
- Consumes: `AdminLeagueController.TransferStanding(int rowId, string targetLeagueId)` aus Task 1.
- Produces: `public async Task<IActionResult> Transfers()` — rendert `~/Views/Admin/LeagueTransfers.cshtml` mit `List<League>` (nur aktive Ligen, nach `SortOrder`/`Name`, Standings nach Stamm/Ersatz und `Position` sortiert).

- [ ] **Step 1: Test für die Übersichts-Action schreiben**

In `AdminLeagueControllerTransferTests` ergänzen:

```csharp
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
```

- [ ] **Step 2: Test laufen lassen — muss fehlschlagen**

Run: `dotnet test tests/Erdi-ERC.Tests/Erdi-ERC.Tests.csproj --filter FullyQualifiedName~Transfers_listsOnlyActiveLeaguesOrdered`
Expected: Compile-Fehler `'AdminLeagueController' does not contain a definition for 'Transfers'`.

- [ ] **Step 3: GET-Action implementieren**

In `AdminLeagueController.cs`, direkt **vor** `TransferStanding`:

```csharp
// ---- Transfer-Übersicht: alle aktiven Ligen mit Roster auf einer Seite ----
[HttpGet]
[Authorize(Policy = "Admin.League.Standings")]
public async Task<IActionResult> Transfers()
{
    var leagues = await _db.Leagues
        .AsNoTracking()
        .Where(l => !l.IsArchived)
        .Include(l => l.Standings)
        .OrderBy(l => l.SortOrder)
        .ThenBy(l => l.Name)
        .ToListAsync();

    foreach (var league in leagues)
        league.Standings = league.Standings
            .OrderBy(s => s.IsReserveDriver)
            .ThenBy(s => s.Position)
            .ToList();

    return View("~/Views/Admin/LeagueTransfers.cshtml", leagues);
}
```

- [ ] **Step 4: View `Views/Admin/LeagueTransfers.cshtml` anlegen**

Skelett mit exakter Struktur; Optik-Regeln inline (keine CSS-Datei anlegen):

```razor
@model List<Erdi_ERC.Models.League>
@{
    ViewData["Title"] = "Fahrer-Transfers";
    ViewData["Kicker"] = "Liga";
    ViewData["HeroTitle"] = "Fahrer-Transfers";
    var leagues = Model;
}

<div class="adm-panel">
    <div class="adm-panel__head">
        <span class="adm-panel__head-title">
            <i class="bi bi-arrow-left-right me-2"></i>Fahrer zwischen Ligen verschieben
        </span>
    </div>
    <div class="adm-panel__body">
        <p class="text-muted">
            Wähle pro Fahrer die Ziel-Liga. Punkte, Siege und Ersatz-Statistik starten im Ziel bei 0;
            Team, Nummer und Ersatz-Status wandern mit. Archivierte Ligen sind ausgeblendet.
        </p>

        @if (leagues.Count == 0)
        {
            <p class="text-muted mb-0">Keine aktiven Ligen vorhanden.</p>
        }
        else
        {
            <div class="transfer-board">
                @foreach (var league in leagues)
                {
                    var mains = league.Standings.Where(s => !s.IsReserveDriver).ToList();
                    var reserves = league.Standings.Where(s => s.IsReserveDriver).ToList();
                    <section class="transfer-column">
                        <header class="transfer-column__head">
                            <span class="fw-semibold">@league.Name</span>
                            <span class="adm-badge ms-2">@mains.Count Stamm@(reserves.Count > 0 ? $" · {reserves.Count} Ersatz" : "")</span>
                        </header>

                        @if (league.Standings.Count == 0)
                        {
                            <p class="text-muted small mb-0">Keine Fahrer in dieser Liga.</p>
                        }
                        else
                        {
                            @foreach (var s in league.Standings)
                            {
                                <div class="transfer-row">
                                    <div class="transfer-row__driver">
                                        <span class="fw-semibold">@s.Driver</span>
                                        @if (s.DriverNumber.HasValue)
                                        {
                                            <span class="text-muted small">#@s.DriverNumber</span>
                                        }
                                        @if (!string.IsNullOrWhiteSpace(s.Team))
                                        {
                                            <span class="text-muted small d-block">@s.Team</span>
                                        }
                                        @if (s.IsReserveDriver)
                                        {
                                            <span class="adm-badge">Ersatz@(!string.IsNullOrWhiteSpace(s.ReserveForDriver) ? $" für {s.ReserveForDriver}" : "")</span>
                                        }
                                    </div>
                                    <form asp-controller="AdminLeague" asp-action="TransferStanding" method="post" class="transfer-row__form">
                                        @Html.AntiForgeryToken()
                                        <input type="hidden" name="rowId" value="@s.RowId" />
                                        <select name="targetLeagueId" class="form-select form-select-sm" required>
                                            <option value="">Ziel-Liga …</option>
                                            @foreach (var other in leagues.Where(x => x.Id != league.Id))
                                            {
                                                <option value="@other.Id">@other.Name</option>
                                            }
                                        </select>
                                        <button type="submit" class="btn btn-sm btn-outline-primary">Verschieben</button>
                                    </form>
                                </div>
                            }
                        }
                    </section>
                }
            </div>
        }
    </div>
</div>

@section Styles {
    <style>
        .transfer-board {
            display: grid;
            grid-template-columns: repeat(auto-fit, minmax(320px, 1fr));
            gap: 1rem;
        }
        .transfer-column {
            border: 1px solid var(--rule);
            border-radius: 12px;
            padding: .9rem 1rem;
            background: rgba(255,255,255,.02);
        }
        .transfer-column__head { margin-bottom: .75rem; }
        .transfer-row {
            display: flex;
            flex-direction: column;
            gap: .5rem;
            padding: .6rem 0;
            border-top: 1px solid var(--rule);
        }
        .transfer-row__form { display: flex; gap: .5rem; align-items: center; }
        .transfer-row__form select { max-width: 190px; }
    </style>
}
```

- [ ] **Step 5: Navigationslink ergänzen**

In `_AdminLayout.cshtml` im Block `@if (canLeague)` (nach „Liga verwalten"):

```razor
@if (canLeagueStandings)
{
    <a class="@Nav("AdminLeague","Transfers")" asp-controller="AdminLeague" asp-action="Transfers">
        <i class="bi bi-arrow-left-right"></i> Fahrer-Transfers
    </a>
}
```

- [ ] **Step 6: Einstiegs-Link in `EditLeague.cshtml` ergänzen**

Im Aktions-Panel nach dem „Fahrer manuell registrieren"-Link:

```razor
<a class="btn btn-outline-primary" asp-controller="AdminLeague" asp-action="Transfers">
    <i class="bi bi-arrow-left-right me-1"></i>Fahrer-Transfer
</a>
```

- [ ] **Step 7: Build + Tests**

Run: `dotnet build Erdi-ERC.slnx`
Expected: 0 Fehler (Razor-View wird beim Build mitkompiliert).

Run: `dotnet test tests/Erdi-ERC.Tests/Erdi-ERC.Tests.csproj --filter FullyQualifiedName~AdminLeagueControllerTransferTests`
Expected: 9 Testfälle bestanden.

- [ ] **Step 8: Doku-Notiz schreiben**

`Docs/Features/fahrer-transfers.md`:

```markdown
---
datum: 2026-11-26
tags: [entwicklung, feature, admin, liga]
status: [erledigt]
---

# Fahrer-Transfers zwischen Ligen

## Was es tut
Admin-Seite `Admin / Liga / Fahrer-Transfers` (`GET /AdminLeague/Transfers`): alle nicht
archivierten Ligen nebeneinander. Pro Fahrer: Ziel-Liga wählen → „Verschieben".

## Regeln
- Verschieben = Zeile in der Quell-Liga löschen, in der Ziel-Liga neu anlegen (ein
  einziger `SaveChanges`, keine Migration).
- Übernommen: Name, Team, Nummer, Ersatz-Status. Punkte, Siege, Strafpunkte und
  Ersatz-Statistik starten bei 0.
- Fahrer steht im Ziel schon (Name, Groß-/Kleinschreibung egal) → Abbruch.
- Nummer im Ziel vergeben → Verschieben ohne Nummer, mit Hinweis.
- Ersatz-Bezug auf einen Stammfahrer, den es im Ziel nicht gibt → Bezug wird geleert.
- Archivierte Ligen sind weder Quelle noch Ziel.
- Nach dem Transfer werden die Tabellen von Ziel- und Quell-Liga neu berechnet; der
  Vorgang landet als `TransferStanding` im Audit-Log.

## Nicht enthalten
Automatische Auf-/Abstiegsberechnung aus der Abschlusstabelle (spätere Stufe) und
öffentliche Wechsel-Meldungen.

## Code
`Controllers/AdminLeagueController.cs` (`Transfers`, `TransferStanding`),
`Views/Admin/LeagueTransfers.cshtml`.
```

- [ ] **Step 9: Commit**

```bash
git add Erdi-ERC/Controllers/AdminLeagueController.cs Erdi-ERC/Views/Admin/LeagueTransfers.cshtml Erdi-ERC/Views/Admin/_AdminLayout.cshtml Erdi-ERC/Views/Admin/EditLeague.cshtml Docs/Features/fahrer-transfers.md tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTransferTests.cs
git commit -m "feat: Transfer-Seite für Fahrer zwischen Ligen"
```

---

## Self-Review-Notizen

- **Spec-Abdeckung:** Seite (Task 2), Endpunkt (Task 1), Doppelzeilen-/Nummern-/Ersatz-Regeln (Task 1 Tests), Archiv-Sperre (Task 1 Test), Audit (Task 1 Code), Doku (Task 2). „Automatische Berechnung" und „öffentliche Meldung" sind bewusst Nicht-Ziele der Spec.
- **Abweichung von der Spec:** Die beiden Actions liegen in `AdminLeagueController` statt `AdminLeagueManagementController`, weil dort bereits die Standings-Logik, `RecalculateAsync` und die passende Policy (`Admin.League`) zu Hause sind. Verhalten unverändert.
- **Typkonsistenz:** `TransferStanding(int rowId, string targetLeagueId)`, `Transfers()` → `List<League>`; beide in Tests und View gleich benannt.
