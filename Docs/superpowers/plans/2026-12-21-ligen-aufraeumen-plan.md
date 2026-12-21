# Ligen aufräumen und Archiv-Sichtbarkeit — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Archivierte Ligen verschwinden aus allen öffentlichen Listen/Zählern, Liga-Einstellungen (CountsTowardOverall, Klonen, Season) verhalten sich korrekt, und die bekannten Ligen-Fallen (Ewige Liste, Rename/Delete, Transfer) sind entschärft.

**Architecture:** Reine Filter- und Controller-/Service-Fixes auf `origin/master`; keine neuen Tabellen (die Tabellen `Teams`/`RaceTeamCars` kommen aus dem Teams-Plan `2026-12-21-teams-mit-auto-plan.md`). Überschneidungen mit dem Teams-Plan sind unten markiert.

**Tech Stack:** ASP.NET Core MVC (net10.0), EF Core + Pomelo MariaDB, xUnit + `SqliteTestContext`, ClosedXML.

**Spec/Quellen:** Befunde der Agents vom 2026-12-21 (Archiv-Leaks, Ligen-Audit). Design-Kontext: `Docs/superpowers/specs/2026-12-21-teams-mit-auto-design.md`, Plan `Docs/superpowers/plans/2026-12-21-teams-mit-auto-plan.md`.

## Global Constraints

- Frischer Branch von `origin/master` (`b8ced8c`), nicht der veraltete Juli-Arbeitsbaum.
- Mutationen mit `.AsTracking()`; EF-Migrationen nur mit `ASPNETCORE_ENVIRONMENT=Development` (dieser Plan braucht keine Migration, außer der Teams-Plan läuft parallel).
- Nach jedem Task `dotnet test tests/Erdi-ERC.Tests` grün; Commits konventionell, ohne Attribution-Zeile.
- Archivierte Ligen sind **nur** auf Ewige Liste, `/Stewarding`, LeagueResults/RaceDetail/AllRaces und geschlossenen Awards sichtbar — überall sonst ausblenden.
- Keine Datenlöschung an Liga-Inhalten außer beim expliziten `DeleteLeague`; RaceWeekendLegs archivierter Ligen bleiben in der DB, werden nur ausgeblendet.

## Review Focus

- Liga wird archiviert/entarchiviert → alle öffentlichen Zähler und Listen ändern sich sofort (Cache!), nicht erst nach TTL.
- `CountsTowardOverall` abwählen und speichern → bleibt nach Reload false.
- `CountsTowardOverall`-Checkbox bei Alt-Ligen, die auf true stehen → bleiben true, bis der Admin sie abwählt.
- „Neue Saison starten" einer Spaß-Liga (CountsTowardOverall=false) → neue Liga erbt false und alle übrigen Einstellungen.
- `CurrentSeason` nachträglich setzen bei Liga mit Rennen ohne `Season` → Punkte verschwinden nicht.
- Liga löschen/ID umbenennen mit Bewerbungen, Waitlist, Awards, DOTD → freundliche Meldung oder saubere Umschreibung, kein 500er.
- Ewige Liste nach Archivieren/Entarchivieren → keine doppelten Sheets, keine veralteten Cache-Daten.

---

### Task B1: Archivierte Ligen aus öffentlichen Seiten und Zählern entfernen

**Files:**
- Modify: `Erdi-ERC/Services/HomeIndexDataService.cs` (BuildAsync, BuildLastWinnersAsync)
- Modify: `Erdi-ERC/Controllers/RacesController.cs` (`Results`, `RaceCalendar`)
- Modify: `Erdi-ERC/Controllers/StatsController.cs` (`Erdi10`)
- Modify: `Erdi-ERC/Controllers/CommunityController.cs` (`ReserveExchange`)
- Test: `tests/Erdi-ERC.Tests/Services/HomeIndexDataServiceTests.cs`
- Test: `tests/Erdi-ERC.Tests/Controllers/RacesControllerArchivedLeaguesTests.cs`
- Test: `tests/Erdi-ERC.Tests/Controllers/StatsControllerArchivedLeaguesTests.cs`
- Test: `tests/Erdi-ERC.Tests/Controllers/CommunityReserveExchangeTests.cs`

**Interfaces:**
- Consumes: `League.IsArchived`, bestehende aktive-ID-Liste `currentLeagueIds` in `HomeIndexDataService.BuildAsync`.
- Produces: keine neuen Signaturen; nur Filter.

- [ ] **Step 1: Failing Tests schreiben**
  - `HomeIndexDataServiceTests`: eine aktive + eine archivierte Liga mit Fahrern, Rennen und kommendem `RaceWeekendLeg` → `LeagueCount` zählt nur aktive, `RaceCount`/`UpcomingCount` nur Rennen/Legs aktiver Ligen, `LeaguePreview` und `LastWinners` enthalten die archivierte Liga nicht. (Bestehende Tests zu Fixtures/CTOR vorher lesen und gleiche Build-Hilfe nutzen.)
  - `RacesControllerArchivedLeaguesTests`: `Results()` liefert nur aktive Ligen; `RaceCalendar()` ignoriert Legs archivierter Ligen.
  - `StatsControllerArchivedLeaguesTests`: `Erdi10()` liefert nur aktive Ligen und keine kommenden Legs archivierter Ligen.
  - `CommunityReserveExchangeTests`: Ersatzfahrer-Zeile aus archivierter Liga erscheint weder in `Entries` noch in `LeagueIds`.
- [ ] **Step 2: Rot** — `dotnet test tests/Erdi-ERC.Tests --filter "HomeIndexDataServiceTests|RacesControllerArchivedLeaguesTests|StatsControllerArchivedLeaguesTests|CommunityReserveExchangeTests"`.
- [ ] **Step 3: Implementieren**
  - `HomeIndexDataService.BuildAsync`:
    - `leagueCount = currentLeagueIds.Count;`
    - `raceCount = await _db.RaceResults.CountAsync(r => currentLeagueIds.Contains(r.LeagueId), ct);`
    - `upcomingCount` und `nextUpcomingEvent`: zusätzlich `currentLeagueIds.Contains(l.LeagueId)`.
    - `leaguePreviewBase`: `.Where(l => !l.IsArchived)`.
    - `nextLegsByLeague`: zusätzlich `currentLeagueIds.Contains(l.LeagueId)`.
  - `BuildLastWinnersAsync`: `leagues`-Query `.Where(l => !l.IsArchived)`.
  - `RacesController.Results`: `.Where(l => !l.IsArchived)`; `calendarRaceCounts` nur für aktive Liga-Ids.
  - `RacesController.RaceCalendar`: aktive Liga-Ids laden, Legs-Query auf `activeIds.Contains(l.LeagueId)` filtern, `ViewBag.Leagues` weiter aus aktiven Ligen.
  - `StatsController.Erdi10`: `leagues`-Query `.Where(l => !l.IsArchived)`; `upcomingLegs` auf aktive Liga-Ids filtern.
  - `CommunityController.ReserveExchange`: `activeIds = await _db.Leagues.Where(l => !l.IsArchived).Select(l => l.Id).ToListAsync();` `standings` auf `activeIds.Contains(s.LeagueId)` filtern; `LeagueIds` aus den verbleibenden Einträgen.
- [ ] **Step 4: Grün** — gleicher Filter, danach volle Suite.
- [ ] **Step 5: Commit** — `fix: archivierte Ligen aus öffentlichen Listen und Zählern entfernen`

---

### Task B2: Constructors-Gesamtwertung, CountsTowardOverall-Checkbox, Klonen aller Einstellungen

**Files:**
- Modify: `Erdi-ERC/Services/OverallConstructorsService.cs`
- Modify: `Erdi-ERC/Services/IStaticDataCache.cs` + `Erdi-ERC/Services/StaticDataCache.cs`
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (`RecalculateAsync`)
- Modify: `Erdi-ERC/Controllers/AdminLeagueManagementController.cs` (`UpdateLeague`, `CloneLeague`, `ArchiveLeague`, `UnarchiveLeague`, `DeleteLeague`)
- Modify: `Erdi-ERC/Controllers/RacesController.cs` (`Constructors`)
- Modify: `Erdi-ERC/Views/Admin/EditLeague.cshtml` (Checkbox)
- Test: `tests/Erdi-ERC.Tests/OverallConstructorsServiceTests.cs`
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueManagementControllerSettingsTests.cs`

**Interfaces:**
- Produces:
  - `OverallConstructorsService.InvalidateCache()` (entfernt den Cache-Key per `IMemoryCache.Remove`; Key-Konstante bleibt privat).
  - `IStaticDataCache.InvalidateOverallConstructors()` (ruft `_cache.Remove("overall-constructors:v2")`; Key-Konstante in `OverallConstructorsService` als `public const string CacheKey = "overall-constructors:v2"`).
- Hinweis Teams-Plan: Task A7 setzt den Filter auf `!l.Teams.Any()` und den Key auf `v2`. Wer B2 zuerst baut, nimmt `!l.Teams.Any()` gleich mit; wer A7 zuerst baut, ergänzt hier `!l.IsArchived` + Season + Invalidierung.

- [ ] **Step 1: Failing Tests schreiben**
  - `OverallConstructorsServiceTests`: archivierte Liga zählt nicht mehr; Liga mit `CurrentSeason = "2027"` zählt nur Rennen mit `Season == "2027"` (Rennen mit `Season == null` zählen nur, solange `CurrentSeason` leer ist); nach `InvalidateCache()` wird neu gerechnet.
  - `AdminLeagueManagementControllerSettingsTests`:
    - `UpdateLeague` mit Formularwert `"false"` (nur Hidden-Feld) setzt `CountsTowardOverall = false`; mit `"true","false"` (Checkbox + Hidden) bleibt true.
    - `CloneLeague` kopiert `Capacity`, `DropWorstResults`, `CurrentSeason`, `NextSeason`, `ApplicationsOpenForNextSeason`, `CountsTowardOverall=false`, `AcceptsApplications=false`, `IsOpenForApplications`, `ApplicationInfo`.
    - `ArchiveLeague`/`UnarchiveLeague` entfernen den Overall-Constructors-Cache (Fake-`IStaticDataCache` zählt Aufrufe).
- [ ] **Step 2: Rot** — `--filter "OverallConstructorsServiceTests|AdminLeagueManagementControllerSettingsTests"`.
- [ ] **Step 3: Implementieren**
  - `OverallConstructorsService`: `public const string CacheKey = "overall-constructors:v2";` Filter `.Where(l => l.CountsTowardOverall && !l.IsArchived && !l.Teams.Any())`; pro Liga Rennen nur wenn `string.IsNullOrWhiteSpace(l.CurrentSeason) || r.Season == l.CurrentSeason`; `public void InvalidateCache() => _cache.Remove(CacheKey);`.
  - `IStaticDataCache`/`StaticDataCache`: `void InvalidateOverallConstructors() => _cache.Remove(OverallConstructorsService.CacheKey);` (Test-/Noop-Implementierungen suchen: `git grep "IStaticDataCache" origin/master -- tests` und dort ergänzen).
  - `AdminLeagueController.RecalculateAsync`: zusätzlich `_staticCache.InvalidateOverallConstructors();`.
  - `AdminLeagueManagementController`: nach `ArchiveLeague`, `UnarchiveLeague`, `DeleteLeague`, `UpdateLeague`, `CloneLeague` jeweils `_staticCache.InvalidateOverallConstructors();`.
  - `RacesController.Constructors`: Ligenliste `.Where(l => l.CountsTowardOverall && !l.IsArchived && !l.Teams.Any())`.
  - `EditLeague.cshtml`: Checkbox **zuerst**, direkt danach `<input type="hidden" name="countsTowardOverall" value="false" />` (ASP.NET Core nimmt den ersten Wert; `Html.CheckBox`-Muster).
  - `UpdateLeague`: Parameter `bool countsTowardOverall = false`.
  - `CloneLeague`: neue `League`-Initialisierung um `Capacity = source.Capacity`, `DropWorstResults = source.DropWorstResults`, `CurrentSeason = source.CurrentSeason`, `NextSeason = source.NextSeason`, `ApplicationsOpenForNextSeason = source.ApplicationsOpenForNextSeason`, `CountsTowardOverall = source.CountsTowardOverall`, `AcceptsApplications = source.AcceptsApplications`, `IsOpenForApplications = source.IsOpenForApplications`, `ApplicationInfo = source.ApplicationInfo` erweitern (Teams-Kopie kommt aus Teams-Plan A4).
- [ ] **Step 4: Grün** — Filter läuft durch.
- [ ] **Step 5: Commit** — `fix: Liga-Einstellungen korrekt speichern, klonen und Gesamtwertung filtern`

---

### Task B3: Ewige Liste — gleiche Sheet-Namen, Snapshot-Aufräumen, Cache leeren

**Files:**
- Modify: `Erdi-ERC/Helpers/EwigeWorkbookHelper.cs`
- Modify: `Erdi-ERC/Controllers/AdminLeagueManagementController.cs` (Archive/Unarchive/Clear/Delete/Rename, `BuildWorksheetName` entfernen)
- Modify: `Erdi-ERC/Controllers/StatsController.cs` (`BuildLiveEwigeSheetsAsync`)
- Test: `tests/Erdi-ERC.Tests/Helpers/EwigeWorkbookHelperTests.cs`
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueManagementEwigeTests.cs`

**Interfaces:**
- Produces: `public static string EwigeWorkbookHelper.BuildSheetName(string value)` — genau die bisherige Regel aus `BuildWorksheetName` (ungültige Zeichen `[ ] * ? / \ :` und `Path.GetInvalidFileNameChars()` entfernen, trimmen, leer → `"Liga"`, auf 31 Zeichen kürzen).

- [ ] **Step 1: Failing Tests schreiben**
  - `BuildSheetName`: kürzt auf 31 Zeichen, entfernt Sonderzeichen, leer → `"Liga"`.
  - `AdminLeagueManagementEwigeTests`: Temp-Verzeichnis als `IWebHostEnvironment.ContentRootPath`; in `data/ewige/active.xlsx` Sheets `"Alt - Fahrer"` und `"Alt - Teams"` anlegen; `UnarchiveLeague` entfernt beide Sheets; mit demselben Namen live existierende Liga → keine Doppelung (Sheet-Löschung).
- [ ] **Step 2: Rot** — `--filter "EwigeWorkbookHelperTests|AdminLeagueManagementEwigeTests"`.
- [ ] **Step 3: Implementieren**
  - `EwigeWorkbookHelper.BuildSheetName` wie oben; `AdminLeagueManagementController.BuildWorksheetName` löschen und Aufrufe auf den Helper umstellen.
  - `StatsController.BuildLiveEwigeSheetsAsync`: Driver- und Team-Sheet-Namen durch `EwigeWorkbookHelper.BuildSheetName($"{leagueLabel} - Fahrer")` bzw. `- Teams` ersetzen.
  - `AdminLeagueManagementController.DeleteArchivedLeagueWorkbookSheetsAsync(string archivedName)`: öffnet das Workbook mit `LoadOrCreateWorkbook`/`EwigeWorkbookHelper.GetPath(_env)`, löscht `BuildSheetName($"{archivedName} - Fahrer")` und `- Teams` falls vorhanden, speichert atomar wie `ExportArchivedLeagueWorkbookAsync`. In `UnarchiveLeague` vor dem Leeren von `ArchivedName` aufrufen (Name vorher merken).
  - `AdminLeagueManagementController` bekommt `IMemoryCache cache` im Konstruktor (DI registriert es); in `ArchiveLeague`, `UnarchiveLeague`, `ClearLeagueData`, `DeleteLeague`, `RenameLeagueId` zusätzlich `_cache.Remove(StatsController.EwigeListeCacheKey)`.
  - `ClearLeagueData` löscht zusätzlich die `Teams` der Liga (`_db.Teams.RemoveRange(_db.Teams.Where(t => t.LeagueId == id))`; `RaceTeamCars` hängen per Cascade dran) — sonst bleibt eine geleerte Liga im Team-Modus. Test: nach `ClearLeagueData` ist `_db.Teams.Any(t => t.LeagueId == id)` false.
- [ ] **Step 4: Grün** — Filter läuft durch.
- [ ] **Step 5: Commit** — `fix: Ewige Liste ohne doppelte Sheets und mit frischem Cache`

---

### Task B4: `CurrentSeason` ohne Punkteverlust

**Files:**
- Modify: `Erdi-ERC/Controllers/AdminLeagueManagementController.cs` (`UpdateLeague`)
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (`UpdateEnteredRace`)
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueCurrentSeasonTests.cs`

**Interfaces:**
- Consumes: `RaceResult.Season` (`string?`), `League.CurrentSeason`.

- [ ] **Step 1: Failing Tests schreiben**
  - `UpdateLeague` setzt erstmals `CurrentSeason = "2027"` (vorher leer) bei 2 Rennen mit `Season == null` und 1 Rennen `"2026"` → die 2 null-Rennen bekommen `"2027"`, das `"2026"`-Rennen bleibt `"2026"`; danach liefert `RebuildLeagueStandingsAsync` Punkte aus den 2027-Rennen.
  - `UpdateLeague` ändert `"2027"` → `"2028"` → null-Rennen bleiben unangetastet.
  - `UpdateEnteredRace` bei Liga mit `CurrentSeason = "2027"` und altem Rennen ohne `Season` setzt `Season = "2027"`; bestehendes `Season = "2026"` bleibt.
- [ ] **Step 2: Rot** — `--filter AdminLeagueCurrentSeasonTests`.
- [ ] **Step 3: Implementieren**
  - `UpdateLeague`: `var oldCurrentSeason = league.CurrentSeason;` vor Zuweisung; nach `SaveChangesAsync`: wenn `string.IsNullOrWhiteSpace(oldCurrentSeason) && !string.IsNullOrWhiteSpace(league.CurrentSeason)` → `await _db.RaceResults.Where(r => r.LeagueId == id && r.Season == null).ExecuteUpdateAsync(s => s.SetProperty(r => r.Season, league.CurrentSeason));`
  - `UpdateEnteredRace`: nach dem Laden der League `race.Season ??= string.IsNullOrWhiteSpace(league.CurrentSeason) ? null : league.CurrentSeason;`
- [ ] **Step 4: Grün** — Filter läuft durch.
- [ ] **Step 5: Commit** — `fix: CurrentSeason nachträglich setzen verliert keine Rennen`

---

### Task B5: Liga-ID umbenennen, Liga löschen, Transfer-Kapazität

**Files:**
- Modify: `Erdi-ERC/Controllers/AdminLeagueManagementController.cs` (`RenameLeagueId`, `DeleteLeague`)
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (`TransferStanding`)
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueManagementRenameDeleteTests.cs`
- Modify: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTransferTests.cs`

**Interfaces:**
- Consumes: Entities mit Liga-Bezug: `Application.TargetLeagueId`, `WaitlistEntry.LeagueId`, `SeasonAwardNomination.LeagueId`, `DotdVote.LeagueId`, `RaceUndoEntry`/`RaceUndoPayload`, `RaceWeekendLeg`, `LeaguePenalty`, `DriverRoleHistory`, `CustomAchievement`, `Team`.

- [ ] **Step 1: Failing Tests schreiben**
  - `RenameLeagueId` schreibt um: `Application.TargetLeagueId`, `WaitlistEntry.LeagueId`, `SeasonAwardNomination.LeagueId`, `DotdVote.LeagueId`, `Team.LeagueId` (wenn Teams-Tabelle existiert) und die `LeagueId` im JSON von `RaceUndoEntries.PayloadJson`; danach existiert keine Zeile mit alter ID.
  - `DeleteLeague` einer archivierten Liga mit Bewerbung (`Application.TargetLeagueId`) → Löschung abgelehnt mit `TempData["AdminMessage"]`, Liga bleibt bestehen. Ohne Bewerbung, aber mit Waitlist/Awards/DOTD/Legs/Strafen/Rolle/Achievements/Undo → Liga gelöscht, keine abhängigen Zeilen übrig.
  - `TransferStanding` bei Ziel-Liga mit `Capacity = 2` und 2 Stammfahrern → abgelehnt, nichts verschoben; Ersatzfahrer-Transfer von der Kapazität unberührt (nur Stammfahrer zählen).
- [ ] **Step 2: Rot** — `--filter "AdminLeagueManagementRenameDeleteTests|AdminLeagueControllerTransferTests"`.
- [ ] **Step 3: Implementieren**
  - `RenameLeagueId` in der Transaktion zusätzlich:
    - `_db.Applications.Where(x => x.TargetLeagueId == oldId).ExecuteUpdateAsync(s => s.SetProperty(x => x.TargetLeagueId, newId))`
    - `_db.WaitlistEntries.Where(x => x.LeagueId == oldId).ExecuteUpdateAsync(...)`
    - `_db.SeasonAwardNominations.Where(x => x.LeagueId == oldId).ExecuteUpdateAsync(...)`
    - `_db.DotdVotes.Where(x => x.LeagueId == oldId).ExecuteUpdateAsync(...)`
    - falls `Teams` existiert (Teams-Plan): `_db.Teams.Where(x => x.LeagueId == oldId).ExecuteUpdateAsync(...)`
    - `RaceUndoEntries`: die umgeschriebenen Einträge laden, `PayloadJson` per `JsonSerializer` in `RaceUndoPayload` umwandeln, `Race.LeagueId = newId` (und oberes `LeagueId`-Feld, falls vorhanden) setzen, neu serialisieren.
  - `DeleteLeague`: In einer Transaktion vor dem Entfernen prüfen: `Applications.AnyAsync(a => a.TargetLeagueId == id)` → Meldung „Bewerbungen verweisen auf die Liga" + Abbruch. Sonst zuerst abhängige Zeilen löschen (`WaitlistEntries`, `SeasonAwardNominations`, `DotdVotes`, `RaceWeekendLegs`, `LeaguePenalties`, `DriverRoleHistories`, `CustomAchievements`, `RaceUndoEntries`, `Teams`), dann Liga entfernen; `DbUpdateException` abfangen und als `TempData["AdminMessage"]` melden.
  - `TransferStanding`: vor dem Verschieben, wenn `!row.IsReserveDriver && target.Capacity.HasValue`: `var mainCount = await _db.DriverStandings.CountAsync(s => s.LeagueId == target.Id && !s.IsReserveDriver);` → `if (mainCount >= target.Capacity.Value)` Meldung „Ziel-Liga ist voll (Capacity …)" und Redirect Transfers.
  - `TransferStanding`: Team-Text-Cache auch leeren, wenn die **Ziel**-Liga im Team-Modus ist (`var targetHasTeams = await _db.Teams.AnyAsync(t => t.LeagueId == target.Id);` → `Team = (sourceHasTeams || targetHasTeams) ? string.Empty : (row.Team ?? string.Empty)`), damit Alt→Team-Transfers keinen Alt-F1-Namen in die Team-Liga tragen. Test: Alt-Liga → Team-Liga ergibt `Team == ""`, Team-Liga → Alt-Liga ebenfalls `""`, Alt → Alt bleibt beim alten Text.
- [ ] **Step 4: Grün** — Filter läuft durch.
- [ ] **Step 5: Commit** — `fix: Liga-ID-Umbenennung, sicheres Löschen und Transfer-Kapazität`

---

### Task B6: Volle Suite und Abschluss

- [ ] **Step 1:** `dotnet build` → keine neuen Fehler/Warnungen.
- [ ] **Step 2:** `dotnet test tests/Erdi-ERC.Tests` → alles grün.
- [ ] **Step 3:** Abgleich mit den 5 Archiv-Lecks + 10 Audit-Befunden: B1 (Leaks 1–5, Legs), B2 (CountsTowardOverall, Klonen, Overall-Archiv/Season/Cache), B3 (Ewige Liste), B4 (CurrentSeason), B5 (Rename/Delete/Transfer-Capacity); F1-only-Mappings bei eigenen Teamnamen → Teams-Plan A4 (`BulkAddStandings`) + A7 (`OverallConstructorsService`).
- [ ] **Step 4: Commit** — etwaige Fixes als `fix: …`.
