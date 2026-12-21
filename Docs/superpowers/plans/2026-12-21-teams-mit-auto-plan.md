# Zweier-Teams mit Auto je Rennen — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fahrer bilden je Liga Zweier-Teams mit eigenem Namen; die Teamwertung ersetzt die Constructors' Championship, und je Rennen wird ein Auto pro Team erfasst und angezeigt.

**Architecture:** Neue Tabellen `Teams` und `RaceTeamCars`; `DriverStanding.TeamId` verknüpft Stammfahrer mit ihrem Team (der Text `DriverStanding.Team` bleibt als Anzeige-Cache synchron). Die Team-Auflösung erweitert `RaceTeamLookup`/`RaceTeamHelper` um `TeamId` (gleiche Reserve-/Gast-Reihenfolge) und `TeamStandingsHelper` berechnet die Wertung. Admin-Seite `AdminLeague/Teams` pflegt Teams; `EnterRace` wählt das Auto je Team; `LeagueResults`/`RaceDetail` zeigen Wertung und Auto.

**Tech Stack:** ASP.NET Core MVC (net10.0), Razor Views, EF Core + Pomelo MariaDB, xUnit-Tests mit `SqliteTestContext`.

**Spec:** `Docs/superpowers/specs/2026-12-21-teams-mit-auto-design.md`

## Global Constraints

- Der lokale Arbeitsbaum ist ein veralteter Juli-Stand: auf einem frischen Branch von `origin/master` (`b8ced8c`) arbeiten, nicht im schmutzigen Arbeitsbaum.
- Jedes `dotnet ef`-Kommando mit `ASPNETCORE_ENVIRONMENT=Development`; vor `database update` den Connection-String prüfen (dev `erditest`). Kein `database update` gegen Prod.
- Migrationen: Collation explizit `utf8mb4_general_ci` im Migrations-Code (Pomelo 9 ignoriert Annotationen).
- Mutations-Reads brauchen `.AsTracking()` (Global-Query-Filter `NoTrackingWithIdentityResolution`).
- Kein Schema-Schritt in CI/Publish; Prod-Migrationen macht der Server-Owner manuell.
- Nach jedem Task: `dotnet test tests/Erdi-ERC.Tests` grün; Commits konventionell (`feat:`/`fix:`/`test:`), ohne Attribution-Zeile (global abgeschaltet).
- Teamwertung: Punkteskala aus `F1ScoringOptions.PointMap` (Fallback `25,21,18,16,14,12,10,8,7,6,5,4,3,2,1`), `RacePointsFactor.Apply(pts, race.PointsPercent)`; Drop-Worst wirkt nicht; kein „Ohne Team"-Bucket mit 0 Punkten.
- Teams gelten je Liga; max. 2 Stammfahrer pro Team (1 erlaubt); Reservefahrer haben nie eine `TeamId`.
- Ein Auto ist ein Name aus `F1TeamsHelper.Teams` oder leer.

## Review Focus

- Fahrer einer Team-Liga ohne `TeamId`, Ersatzfahrer ohne auflösbaren Hauptfahrer, Gast ohne Hauptfahrer → Punkte müssen in „Ohne Team" landen, nicht verschwinden.
- Abgebrochenes Rennen (`PointsPercent` 50/75) → Teamwertung und Auto-Zeilen müssen denselben Faktor verwenden wie die Fahrertabelle.
- Team umbenennen / Fahrer entfernen / zum Ersatzfahrer umschalten → `DriverStanding.Team`-Text und `TeamId` dürfen nicht auseinanderlaufen.
- Rennen bearbeiten, löschen, Undo → `RaceTeamCars` dürfen weder Waisen hinterlassen noch beim Undo verloren gehen.
- Ersatz-/Gast-Zuordnung pro Rennen und Cross-League-Transfer → Team-Zuordnung der Hauptfahrer und Leeren der `TeamId` beim Transfer.
- Teamname doppelt (nur Groß-/Kleinschreibung/Leerzeichen verschieden) → muss abgelehnt werden.

---

### Task 1: Datenmodell, DbContext und Migration

**Files:**
- Create: `Erdi-ERC/Models/Team.cs`
- Modify: `Erdi-ERC/Models/League.cs` (Navigation `Teams`)
- Modify: `Erdi-ERC/Models/Erdi10ViewModel.cs` (`DriverStanding.TeamId`, `RaceResult.TeamCars`)
- Modify: `Erdi-ERC/Data/AppDbContext.cs`
- Create: `Erdi-ERC/Migrations/<timestamp>_AddTeamsAndRaceCars.cs` (+Designer, Snapshot)
- Test: `tests/Erdi-ERC.Tests/Models/TeamModelTests.cs`

**Interfaces:**
- Produces: `Team { int Id; string LeagueId; string Name }`, `RaceTeamCar { int Id; int RaceResultId; int TeamId; string Car }`, `DriverStanding.TeamId` (`int?`), `League.Teams`, `RaceResult.TeamCars`, `AppDbContext.Teams`, `AppDbContext.RaceTeamCars`.

- [ ] **Step 1: Failing Test schreiben** — `SqliteTestContext` anlegen, `Team` + `DriverStanding { TeamId = team.Id }` + `RaceTeamCar` speichern, in `ctx.NewContext()` prüfen: Team wieder ladbar, Standings-`TeamId` gesetzt, doppeltes `(RaceResultId, TeamId)` wirft `DbUpdateException`.
- [ ] **Step 2: Test laufen lassen** — `dotnet test tests/Erdi-ERC.Tests --filter TeamModelTests`; erwartet: Compile-Fehler/FAIL (Typen fehlen).
- [ ] **Step 3: Implementieren**
  - `Models/Team.cs` mit beiden Klassen wie oben (Namespace `Erdi_ERC.Models`).
  - `League.cs`: `public List<Team> Teams { get; set; } = new();`
  - `Erdi10ViewModel.cs`: `DriverStanding.TeamId` (`public int? TeamId { get; set; }`), `RaceResult.TeamCars` (`public List<RaceTeamCar> TeamCars { get; set; } = new();`).
  - `AppDbContext`: DbSets; Konfiguration:
    - `Team`: Key `Id`, `LeagueId` MaxLength 64 required, `Name` MaxLength 128 required, Unique-Index `(LeagueId, Name)`, `League.HasMany(x => x.Teams).WithOne().HasForeignKey(x => x.LeagueId).OnDelete(DeleteBehavior.Cascade)`.
    - `DriverStanding`: `HasOne<Team>().WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.SetNull)`, Index auf `TeamId`.
    - `RaceTeamCar`: Key `Id`, `Car` MaxLength 128, Unique-Index `(RaceResultId, TeamId)`, FK `RaceResultId` → `RaceResults.RowId` Cascade, FK `TeamId` → `Teams.Id` Cascade.
  - Migration erzeugen: `$env:ASPNETCORE_ENVIRONMENT='Development'; dotnet ef migrations add AddTeamsAndRaceCars --project Erdi-ERC`; im erzeugten Code Collation `utf8mb4_general_ci` für `Teams.Name` prüfen/nachsetzen.
- [ ] **Step 4: Tests grün** — `dotnet test tests/Erdi-ERC.Tests --filter TeamModelTests` → PASS.
- [ ] **Step 5: Commit** — `feat: Teams und RaceTeamCars im Datenmodell`

---

### Task 2: Team-Auflösung und Teamwertung als Helper

**Files:**
- Modify: `Erdi-ERC/Helpers/RaceTeamLookup.cs`
- Modify: `Erdi-ERC/Helpers/RaceTeamHelper.cs`
- Create: `Erdi-ERC/Helpers/TeamStandingsHelper.cs`
- Test: `tests/Erdi-ERC.Tests/Helpers/TeamStandingsHelperTests.cs`
- Test: `tests/Erdi-ERC.Tests/Helpers/RaceTeamHelperTeamIdTests.cs`

**Interfaces:**
- Produces:
  - `RaceTeamLookup.TeamIdOf(string? driverName) -> int?`
  - `RaceTeamHelper.ResolveTeamIdForRaceDriver(RaceTeamLookup lookup, RaceResult race, string? driverName) -> int?`
  - `TeamStandingsHelper.Compute(IReadOnlyCollection<Team> teams, IReadOnlyCollection<DriverStanding> standings, IEnumerable<RaceResult> races, int[] pointMap) -> List<TeamStandingRow>`
  - `TeamStandingsHelper.ResolveCarForTeam(RaceResult race, int? teamId) -> string?`
  - `TeamStandingRow { int? TeamId; string TeamName; List<string> Drivers; decimal Points; int P1, P2, P3, Top5, Top10; int? Best; int Podium; int Dnf; int Events }`

- [ ] **Step 1: Failing Tests schreiben**
  - `ResolveTeamIdForRaceDriver`: eigener Fahrer mit `TeamId` → dessen Id; Reserve mit Renn-Override auf Hauptfahrer → `TeamId` des Hauptfahrers; Reserve nur mit Standard `ReserveForDriver` → `TeamId` des Hauptfahrers; Gast mit `GuestAssignments`-Hauptfahrer → dessen `TeamId`; Fahrer ohne Team → `null`.
  - `Compute`: Team A (Fahrer A1, A2) + Team B (B1): Punkte = Summe der beiden A-Fahrer, `RacePointsFactor` 50 % bei `PointsPercent = 50`, P1..Dnf/Events korrekt; Fahrer ohne Team mit Punkten → Zeile „Ohne Team"; Fahrer ohne Team mit 0 Punkten → keine Zeile; Ersatz mit Override zählt zu Team des Hauptfahrers; `ResolveCarForTeam` liefert die gespeicherte Karre oder `null`.
  - Punkteskala `[25,18,15]` (kleine Test-Map) verwenden.
- [ ] **Step 2: Tests rot laufen lassen** — `dotnet test tests/Erdi-ERC.Tests --filter "TeamStandingsHelperTests|RaceTeamHelperTeamIdTests"`.
- [ ] **Step 3: Implementieren**
  - `RaceTeamLookup.TeamIdOf`: `FindDriver(name)?.TeamId`.
  - `ResolveTeamIdForRaceDriver`: Reihenfolge wie `ResolveTeamForRaceDriver`: `ReserveMainDriver` → `TeamIdOf`, sonst `GuestMainDriver` → `TeamIdOf`, sonst eigene Zeile `TeamId`, sonst `IsReserveDriver && ReserveForDriver` → `TeamIdOf`; jeweils nur zurückgeben, wenn nicht `null`.
  - `TeamStandingsHelper.Compute`: Buckets per `TeamId` plus `int? null`-Bucket „Ohne Team"; je Finish `ResolveTeamIdForRaceDriver` (nur Ids, die in `teams` existieren, sonst Ohne-Team); Punkte nur bei `Position > 0` mit `RacePointsFactor.Apply`; `Podium` = Finishes mit Position 1–3; `Events` = distinct `race.RowId` je Bucket (alle Finishes inkl. DNF); `Drivers` aus Standings mit passender `TeamId` und `!IsReserveDriver`; Sortierung Punkte↓, P1↓, P2↓, P3↓, Name↑; „Ohne Team" nur wenn `Points > 0`.
- [ ] **Step 4: Tests grün** — gleicher Filter → PASS.
- [ ] **Step 5: Commit** — `feat: TeamId-Auflösung und Teamwertungs-Helper`

---

### Task 3: Admin-Seite Teams (anlegen, Fahrer zuordnen, umbenennen, löschen)

**Files:**
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs`
- Create: `Erdi-ERC/Views/Admin/Teams.cshtml`
- Modify: `Erdi-ERC/Views/Admin/EditLeague.cshtml` (Link „Teams verwalten")
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTeamsTests.cs`

**Interfaces:**
- Consumes: `Team`, `DriverStanding.TeamId`, `AdminLeagueController.RecalculateAsync`, `_audit`.
- Produces (Actions in `AdminLeagueController`, Policy `Admin.League`):
  - `GET Teams(string leagueId)` → View „~/Views/Admin/Teams.cshtml", Model `League` inkl. `Teams` + `Standings`.
  - `POST SaveTeam(string leagueId, int? teamId, string name, string? driver1, string? driver2)`
  - `POST DeleteTeam(int teamId, string leagueId)`

- [ ] **Step 1: Failing Tests schreiben** (Controller wie in `AdminLeagueControllerTransferTests.BuildController` bauen)
  - `SaveTeam` legt Team an, ordnet 2 Stammfahrer zu, setzt `TeamId` und Text `Team` auf den Teamnamen.
  - 3. Fahrer / Doppel-Zuordnung / unbekannter Fahrer / Reservefahrer / leerer Name → Redirect mit `TempData["AdminMessage"]` als Fehler, nichts gespeichert.
  - Doppelter Name (case-insensitive, mit Leerzeichen) in derselben Liga → abgelehnt; gleicher Name in anderer Liga erlaubt.
  - Umbenennen aktualisiert `Team.Name` und Text `Team` der Mitglieder; Fahrer entfernen → `TeamId = null`, `Team = ""`.
  - `DeleteTeam` löscht Team ohne `RaceTeamCars` und leert die Mitglieder; mit `RaceTeamCars` abgelehnt.
- [ ] **Step 2: Rot** — `--filter AdminLeagueControllerTeamsTests`.
- [ ] **Step 3: Implementieren**
  - `Teams`-GET: `Leagues.Include(l => l.Teams).Include(l => l.Standings)`; 404 wenn nicht vorhanden.
  - `SaveTeam`: Validierungen in obiger Reihenfolge; Fahrer müssen in `league.Standings` mit `!IsReserveDriver` existieren (Trim, OrdinalIgnoreCase); `teamId == null` → neues `Team`; alte Mitglieder dieses Teams, die nicht mehr in der Liste sind → `TeamId = null; Team = ""`; neue Mitglieder → `TeamId = team.Id; Team = team.Name`; `name` trimmen; `await _db.SaveChangesAsync()`; `Audit` „SaveTeam"; Redirect `Teams(leagueId)`.
  - `DeleteTeam`: `RaceTeamCars.AnyAsync(c => c.TeamId == teamId)` → Fehlermeldung; sonst Mitglieder leeren, Team löschen, Audit.
  - `Teams.cshtml`: pro Team Card mit Formular (Name, zwei Fahrer-Selects aus verfügbaren Stammfahrern inkl. aktueller Mitglieder), Löschen-Button mit Bestätigung; unten Formular „Neues Team". Stilklassen wie `EditLeague.cshtml` (`adm-panel`, `form-control`).
  - `EditLeague.cshtml` Header-Buttons: Link `asp-controller="AdminLeague" asp-action="Teams" asp-route-leagueId="@Model.Id"` „Teams verwalten".
- [ ] **Step 4: Grün** — Filter läuft durch.
- [ ] **Step 5: Commit** — `feat: Admin-Seite für Zweier-Teams`

---

### Task 4: Ligen-Admin an Teams anpassen (EditLeague, SaveStandings, Transfer, Klonen)

**Files:**
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (`SaveStanding`, `SaveAllStandings`, `BulkAddStandings`, `TransferStanding`)
- Modify: `Erdi-ERC/Controllers/AdminLeagueManagementController.cs` (`CloneLeague`, `EditLeague`)
- Modify: `Erdi-ERC/Views/Admin/EditLeague.cshtml`
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTeamsModeTests.cs`
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueManagementCloneLeagueTests.cs`
- Modify: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTransferTests.cs`

**Interfaces:**
- Consumes: `Team`, `DriverStanding.TeamId`, `TeamStandingsHelper` (nur indirekt).
- Produces: Team-Modus-Erkennung `bool hasTeams = await _db.Teams.AnyAsync(t => t.LeagueId == leagueId);` in `SaveStanding`/`SaveAllStandings`/`TransferStanding`.

- [ ] **Step 1: Failing Tests schreiben**
  - `SaveAllStandings` in Liga mit Team: übermitteltes Freitext-`team` wird ignoriert, `Team`-Text und `TeamId` bestehender Mitglieder bleiben; Umschalten auf Ersatzfahrer leert `TeamId` + `Team`.
  - Ohne Teams (Alt-Liga): Freitext-`team` wird weiter gespeichert (bestehendes Verhalten).
  - `BulkAddStandings` in Liga mit Team: Teamnamen aus dem Text-Import werden ignoriert (`Team = ""`, `TeamId = null`) — der F1-Filter darf den Text-Cache nicht leeren/überschreiben; in Alt-Ligen bleibt der F1-Filter wie heute.
  - `TransferStanding` aus Team-Liga: Ziel-Zeile hat `TeamId == null` und `Team == ""`; aus Alt-Liga: `Team` wird weiter mitgenommen (bestehender Test bleibt grün).
  - `CloneLeague`: Teams + `TeamId`-Zuordnung werden in die neue Liga kopiert (neue Team-Ids, gleiche Namen, Fahrer zeigen auf die neuen Teams).
  - `EditLeague`-GET liefert `Teams` geladen (`Model.Teams`).
- [ ] **Step 2: Rot** — `--filter "AdminLeagueControllerTeamsModeTests|AdminLeagueManagementCloneLeagueTests|AdminLeagueControllerTransferTests"`.
- [ ] **Step 3: Implementieren**
  - `SaveStanding`: wenn `hasTeams` → `normalizedTeam` aus `team`-Input ignorieren (bestehenden Wert erhalten, bei neuer Zeile `""`); wenn `isReserveDriver` → `entity.TeamId = null` und bei `hasTeams` `entity.Team = ""`.
  - `SaveAllStandings`: gleiche Regel pro Zeile (`hasTeams` einmal vor der Schleife laden); bei Ersatz-Umschaltung `TeamId = null`, `Team = ""` (bei `hasTeams`).
  - `BulkAddStandings`: `hasTeams` prüfen; wenn true, Team-Text nicht gegen `F1TeamsHelper` filtern, sondern leer lassen (`Team = ""`).
  - `TransferStanding`: `var sourceHasTeams = await _db.Teams.AnyAsync(t => t.LeagueId == source.Id);` neue Zeile `Team = sourceHasTeams ? string.Empty : (row.Team ?? string.Empty)`, `TeamId` nicht setzen.
  - `CloneLeague`: Source `.Include(l => l.Teams)`; neue `Team`-Zeilen mit `LeagueId = finalId`, `Name = t.Name`; `SaveChangesAsync`; Map `oldTeamId -> newTeamId`; beim Kopieren der Standings `TeamId = s.TeamId.HasValue && map.TryGetValue(...) ? newId : null`.
  - `AdminLeagueManagementController.EditLeague`: `.Include(l => l.Teams)`.
  - `EditLeague.cshtml`: `var isTeamLeague = Model.Teams.Any(); var teamNameById = Model.Teams.ToDictionary(t => t.Id, t => t.Name);` Bei `isTeamLeague` die Team-`<select>`-Zelle durch Text ersetzen (`@(s.TeamId.HasValue && teamNameById.TryGetValue(s.TeamId.Value, out var tn) ? tn : "–")`) und für die Neu-Zeile ein `<input type="hidden" name="team" value="" />` (Arrays bleiben indexgleich). Bei `!isTeamLeague` bleibt alles wie heute.
- [ ] **Step 4: Grün** — Filter läuft durch, danach volle Suite.
- [ ] **Step 5: Commit** — `feat: Fahrer-, Transfer- und Klon-Logik für Team-Ligen`

---

### Task 5: Auto je Team beim Rennen eintragen, bearbeiten, löschen, Undo

**Files:**
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (`EnterRace`, `EditRace`, `SaveEnteredRace`, `UpdateEnteredRace`, `DeleteRace`, `UndoDeleteRace`)
- Modify: `Erdi-ERC/Models/RaceUndoPayload.cs`
- Modify: `Erdi-ERC/Views/Admin/EnterRace.cshtml`
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerRaceTeamCarTests.cs`

**Interfaces:**
- Produces:
  - `public class TeamCarInput { public int TeamId { get; set; } public string? Car { get; set; } }`
  - Parameter `TeamCarInput[]? teamCars = null` an `SaveEnteredRace` und `UpdateEnteredRace`.
  - `RaceTeamCarSnapshot { int TeamId; string Car }` in `RaceUndoPayload.TeamCars`.

- [ ] **Step 1: Failing Tests schreiben**
  - `SaveEnteredRace` mit `teamCars` speichert Zeile (kanonischer Name aus `F1TeamsHelper`), unbekanntes Auto bzw. fremde Team-Id der anderen Liga wird ignoriert, leeres Auto legt keine Zeile an.
  - `UpdateEnteredRace` ändert das Auto, leert es (Zeile weg), und ersetzt alte Zuordnungen.
  - `DeleteRace` entfernt die `RaceTeamCars`; `UndoDeleteRace` stellt sie mit TeamId + Car wieder her.
- [ ] **Step 2: Rot** — `--filter AdminLeagueControllerRaceTeamCarTests`.
- [ ] **Step 3: Implementieren**
  - `EnterRace`-GET: `.Include(l => l.Teams)`; `EditRace`-GET: `.Include(r => r.TeamCars)`.
  - Privater Helper `ApplyRaceTeamCarsAsync(RaceResult race, string leagueId, TeamCarInput[]? inputs)`: gültige Team-Ids der Liga laden; bestehende `RaceTeamCars` (AsTracking) des Rennens laden; pro Input: `Car` trimmen, gegen `F1TeamsHelper.Teams` (OrdinalIgnoreCase) auf kanonischen Namen abbilden, sonst leer; leer → bestehende Zeile entfernen; sonst anlegen/aktualisieren; Inputs für unbekannte/fremde Team-Ids ignorieren; Zeilen für Teams, die nicht im Input vorkommen, unangetastet lassen.
  - In `SaveEnteredRace` nach `ApplyRaceEntriesAsync` aufrufen; in `UpdateEnteredRace` nach dem `RemoveRange` der Details aufrufen (vor `SaveChangesAsync`).
  - `DeleteRace`: `.Include(r => r.TeamCars)`, Payload `TeamCars` füllen, `_db.RaceTeamCars.RemoveRange(race.TeamCars)`; `UndoDeleteRace`: Zeilen wieder anlegen.
  - `EnterRace.cshtml`: Block „Auto je Team" (nur `@if (Model.Teams.Any())`), pro Team: `<input type="hidden" name="teamCars[@i].TeamId" value="@team.Id" />` + `<select name="teamCars[@i].Car">` mit Option `""` („– nicht erfasst") und `F1TeamsHelper.Teams`; Vorbelegung aus `existing?.TeamCars`.
- [ ] **Step 4: Grün** — Filter läuft durch.
- [ ] **Step 5: Commit** — `feat: Auto je Team beim Renn-Ergebnis erfassen`

---

### Task 6: Öffentliche Anzeige — Teamwertung und Auto je Rennen

**Files:**
- Modify: `Erdi-ERC/Controllers/RacesController.cs` (`LeagueResults`, `RaceDetail`)
- Modify: `Erdi-ERC/Models/Erdi10ViewModel.cs` (`RaceResultDetailRow.Car`)
- Modify: `Erdi-ERC/Views/Races/LeagueResults.cshtml`
- Modify: `Erdi-ERC/Views/Races/RaceDetail.cshtml`
- Test: `tests/Erdi-ERC.Tests/Controllers/RacesControllerTeamDisplayTests.cs`

**Interfaces:**
- Consumes: `TeamStandingsHelper.Compute`, `TeamStandingsHelper.ResolveCarForTeam`, `RaceTeamHelper.ResolveTeamIdForRaceDriver`.
- Produces: `RaceResultDetailRow.Car` (`string`, Default `""`); `LeagueResults`-Action lädt `l.Teams`, `Races.TeamCars` und `Races.GuestAssignments`; `RaceDetail`-Action lädt `r.TeamCars` und `r.GuestAssignments`.

- [ ] **Step 1: Failing Tests schreiben**
  - `RaceDetail` liefert für Fahrer eines Teams das gespeicherte Auto in `Rows[i].Car`; ohne `RaceTeamCar` leer; Ersatzfahrer mit Override bekommt das Auto des Teams des Hauptfahrers.
  - `LeagueResults`-ViewModel/View-Daten: bei Liga mit Teams ist `League.Teams` geladen, bei Alt-Liga leer (Fallback bleibt der alte Constructors-Pfad).
- [ ] **Step 2: Rot** — `--filter RacesControllerTeamDisplayTests`.
- [ ] **Step 3: Implementieren**
  - `LeagueResults`: Includes erweitern (`.Include(l => l.Teams)`, `.ThenInclude(r => r.TeamCars)`, `.ThenInclude(r => r.GuestAssignments)`).
  - `LeagueResults.cshtml`: `var isTeamLeague = Model.League.Teams.Any();` Beim Rendern der Constructors-Sektion: wenn `isTeamLeague` → `TeamStandingsHelper.Compute(Model.League.Teams, Model.League.Standings, Model.Races, pointMap)` und die neue Sektion „Teamwertung" (Chip „Teams", Spalten wie Constructors, Teamname ohne F1-Farbe, Fahrerlinks, „Ohne Team"-Zeile) ausgeben; sonst bisheriger Constructors-Code unverändert. Bei den Renn-Karten (nach dem Winner) je `race.TeamCars`-Zeile einen Chip `Teamname · Car` rendern (Teamname aus `Model.League.Teams`).
  - `RaceDetail`: `.Include(r => r.TeamCars).Include(r => r.GuestAssignments)`; `var lookup = new RaceTeamLookup(league.Standings);`; `Car = TeamStandingsHelper.ResolveCarForTeam(race, RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, f.Driver)) ?? ""` für beide Row-Listen; `RaceDetail.cshtml`: in der Team-Spalte das Auto anzeigen (`@row.Car`, wenn nicht leer).
  - `RaceResultDetailRow.Car` ergänzen.
- [ ] **Step 4: Grün** — Filter läuft durch; `DesignContractTests` mitlaufen lassen.
- [ ] **Step 5: Commit** — `feat: Teamwertung und Auto je Rennen auf der Results-Seite`

---

### Task 7: Team-Ligen aus der ligaübergreifenden Constructors-Wertung nehmen

**Files:**
- Modify: `Erdi-ERC/Services/OverallConstructorsService.cs`
- Modify: `Erdi-ERC/Controllers/RacesController.cs` (`Constructors`)
- Test: `tests/Erdi-ERC.Tests/OverallConstructorsServiceTests.cs`

**Interfaces:**
- Consumes: `League.Teams`.
- Produces: Filter `l.CountsTowardOverall && !l.Teams.Any()` in Service und Controller; Cache-Key `overall-constructors:v2`.

- [ ] **Step 1: Failing Test schreiben** — zwei Ligen mit `CountsTowardOverall = true`: Liga A mit Team-Modus (mind. eine `Team`-Zeile), Liga B ohne; Ergebnis enthält nur die Teams aus Liga B; ohne Teams zählt A wie bisher.
- [ ] **Step 2: Rot** — `--filter OverallConstructorsServiceTests`.
- [ ] **Step 3: Implementieren** — Filter + Cache-Key in `ComputeUncachedAsync` (Teams-Navigation inkludieren oder Unterabfrage); gleicher Filter in `RacesController.Constructors` für die Ligenliste.
- [ ] **Step 4: Grün** — Filter läuft durch.
- [ ] **Step 5: Commit** — `feat: Team-Ligen nicht in der Gesamt-Constructors-Wertung`

---

### Task 8: Volle Suite und Handprobe

- [ ] **Step 1:** `dotnet build` → keine Fehler/Warnungen, die neu sind.
- [ ] **Step 2:** `dotnet test tests/Erdi-ERC.Tests` → alle Tests grün.
- [ ] **Step 3:** Kurzprüfung der Spec-Abschnitte: Datenmodell (Task 1), Ersatz-/Gast-Regel (Task 2), Admin-Teams (Task 3), EditLeague/Transfer/Klon (Task 4), EnterRace/Undo (Task 5), Anzeige (Task 6), Gesamtwertung (Task 7). `/Community/Teams` einmal öffnen und prüfen, dass die über den Text-Cache angezeigten Teamnamen stimmen (kein Code-Task laut Spec).
- [ ] **Step 4: Commit** — etwaige Fixes als `fix: …`.
