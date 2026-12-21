# Liga-Assistent: Liga und Fahrer eintragen idiotensicher — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Alles rund um Liga pflegen, Fahrer eintragen, Teams bilden und Rennen eintragen wird so geführt und in so einfacher Sprache erklärt, dass ein Viertklässler es ohne Nachfragen schafft.

**Architecture:** Reine Razor-/View- und Text-Änderungen auf den bestehenden Admin-Seiten (`EditLeague.cshtml`, `Teams.cshtml`, `EnterRace.cshtml`) plus ein kleiner Helper `LeagueSetupHelper` für die Schrittleiste. Alle vorhandenen Formularfelder, `name`-Attribute, IDs, Klassen und Controller-Aktionen bleiben unverändert, damit Model-Binding, JS und Tests weiter funktionieren. Ein neues Design/Styling nur über bestehende Bootstrap-/`adm-*`-Klassen und Tokens aus `01-tokens.css`.

**Tech Stack:** ASP.NET Core MVC (net10.0), Razor Views, bestehendes `wwwroot/css/site/06-pages-and-admin.css` (und Bundle), xUnit + `DesignContractTests`.

**Grundlage:** Brainstorm 2026-12-21 (Bastian: „muss so scheiße einfach werden zum verstehen ^^") und `Docs/design-state.md` (Profil Race Control / Broadcast bleibt).

## Global Constraints

- Frischer Branch von `origin/master` bzw. laufendem Feature-Branch; nicht der veraltete Juli-Arbeitsbaum.
- Design-Vorgaben aus `Docs/design-state.md`: Tokens aus `01-tokens.css`, keine neuen Farben/Fonts/Abhängigkeiten, keine externen Requests, bestehende `adm-*`-Klassen nutzen, WCAG 2.2 AA (Kontrast, Labels, Fokus, 44px Touch-Ziele), 320 px ohne Überlauf, `prefers-reduced-motion` respektieren.
- Geschützte Haken aus `docs/design-state.md` §8 nicht umbenennen: `.race-position-select`, `.dnf-driver-check`, `#dnfList`, `name="positions"`, `name="dnfDrivers"`, `data-theme`, `body.team-*`, `.race-lights*`, verbotene Klassen aus `DesignContractTests`.
- Alle vorhandenen Formular-`name`-Attribute und Post-Aktionen bleiben bestehen; keine Business-Logik in Views.
- Sprache: einfaches Deutsch, kurze Sätze, keine Fachbegriffe (kein „Constructors", „Drop", „Cap", „Model-Binding"), konkrete nächste Schritte statt „Fehler".
- Commits konventionell ohne Attribution-Zeile; nach jedem Task `dotnet test tests/Erdi-ERC.Tests/Erdi-ERC.Tests.csproj` grün.

## Review Focus

- Ein Fahrer, der schon in einem Team ist, darf in den Team-Auswahlfeldern nicht als „frei" angeboten werden; sind keine freien Fahrer da, erklärt die Seite das und zeigt den Weg zurück.
- Fehlermeldung im Formular: die bereits gemachten Eingaben bleiben stehen (kein leerer Bildschirm, kein Verlust).
- Zerstörende Aktionen (Fahrer entfernen, Team löschen, Liga leeren, Rennen löschen) sagen in einem Satz, was passiert, und fragen nach.
- Doppelklick auf „Speichern" legt nichts doppelt an (Button nach Klick deaktiviert, Text „Wird gespeichert …").
- EnterRace: alle JS-Haken (`.race-position-select`, `.dnf-driver-check`, `#dnfList`, Gast-/Reserve-JS, `enterRaceForm`-Submit) funktionieren nach dem Umbau weiter; Prüf-Zusammenfassung zeigt leere Felder als „—" an.
- Ansicht bleibt auf Handy (320 px) und Desktop lesbar; Details-Bereiche sind per Tastatur öffnen- und schließbar.

---

### Task 1: Schrittleiste „So richtest du die Liga ein" + einfache Sprache auf der Liga-Seite

**Files:**
- Create: `Erdi-ERC/Helpers/LeagueSetupHelper.cs`
- Create: `Erdi-ERC/Views/Shared/_LeagueSetupSteps.cshtml`
- Modify: `Erdi-ERC/Views/Admin/EditLeague.cshtml`
- Test: `tests/Erdi-ERC.Tests/Helpers/LeagueSetupHelperTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record LeagueSetupStep(string Key, string Title, string Description, bool IsDone, string ActionUrl, string ActionLabel);`
  - `public static class LeagueSetupHelper { public static List<LeagueSetupStep> Build(bool isArchived, int mainDriverCount, int teamCount, int driversWithoutTeam, int raceCount, bool hasCurrentSeason, Func<string, string> urlFor); }`
  - Steps in order:
    1. Key `"basis"`, Titel `"Name und Saison"`, IsDone = `hasCurrentSeason`, Beschreibung fertig: `"Name und Saison sind gesetzt."`, offen: `"Trage ein, welche Saison gerade läuft (z. B. 2027)."`, ActionUrl `"#liga-details"`, Label `"Namen und Saison eintragen"`.
    2. Key `"fahrer"`, Titel `"Fahrer eintragen"`, IsDone = `mainDriverCount > 0`, fertig: `"{n} Fahrer sind eingetragen."`, offen: `"Trage zuerst die Fahrer ein, die mitspielen."`, ActionUrl `"#standings"`, Label `"Fahrer eintragen"`.
    3. Key `"teams"`, Titel `"Teams bilden"`, IsDone = `teamCount > 0 && driversWithoutTeam == 0`, fertig: `"{teamCount} Teams sind fertig — jeder Fahrer hat ein Team."`, offen: `driversWithoutTeam > 0 ? "{n} Fahrer haben noch kein Team." : "Lege Teams mit je zwei Fahrern an."`, ActionUrl = `urlFor("teams")`, Label `"Teams bilden"`.
    4. Key `"rennen"`, Titel `"Rennen eintragen"`, IsDone = `raceCount > 0`, fertig: `"{n} Rennen sind eingetragen."`, offen: `"Trage das erste Rennergebnis ein."`, ActionUrl = `urlFor("rennen")`, Label `"Rennen eintragen"`.
  - `urlFor("teams")` → `/AdminLeague/Teams?leagueId=...`; `urlFor("rennen")` → `/AdminLeague/EnterRace?leagueId=...` (der View übergibt die URLs per Closure).

- [ ] **Step 1: Failing Tests schreiben** — `LeagueSetupHelperTests`: alle offen (0 Fahrer, 0 Teams, 0 Rennen, keine Saison) → 4 × IsDone false, Reihenfolge basis/fahrer/teams/rennen; 5 Fahrer 0 Teams → fahrer fertig, teams offen mit `"5 Fahrer haben noch kein Team."`; 4 Fahrer 2 Teams, 0 ohne Team → teams fertig; 3 Rennen → rennen fertig; `hasCurrentSeason = true` → basis fertig. Exakte `Title`/`ActionLabel`-Werte wie oben.
- [ ] **Step 2: Rot** — `dotnet test tests/Erdi-ERC.Tests --filter LeagueSetupHelperTests`.
- [ ] **Step 3: Implementieren**
  - `LeagueSetupHelper` (Hilfstexte exakt wie in Interfaces; Zählwerte im Text mit `n` einsetzen).
  - `_LeagueSetupSteps.cshtml` (Model `List<LeagueSetupStep>`): `<nav aria-label="Liga einrichten">` mit 4 Karten (Bootstrap-Grid `row row-cols-1 row-cols-md-2 row-cols-xl-4 g-2`), je Karte: Nummer `i+1`, Titel, Icon `bi-check-circle-fill` (fertig) bzw. `bi-circle` (offen), Beschreibung, Button/Link `ActionUrl` `ActionLabel`; erster offener Schritt bekommt `border-primary`/`btn-primary`, fertige `btn-outline-success`, spätere offene `btn-outline-secondary`. Wenn `isArchived`, rendert die View die Leiste nicht.
  - `EditLeague.cshtml`: oben nach dem Hero (vor den Undo-Hinweisen) die Leiste rendern; Werte: `mainDriverCount = mainCount`, `teamCount = Model.Teams.Count`, `driversWithoutTeam = Model.Standings.Count(s => !s.IsReserveDriver && !string.IsNullOrWhiteSpace(s.Driver) && s.TeamId == null)`, `raceCount = Model.Races.Count`, `hasCurrentSeason = !string.IsNullOrWhiteSpace(Model.CurrentSeason)`.
  - **Einfache Sprache auf der Seite:**
    - Hero-Subtitle: `"Hier stellst du ein, wie die Liga heißt, wer mitfährt und welche Rennen gefahren wurden."`
    - Formular-Karte `id="liga-details"`, Überschrift „Name und Saison" mit Satz `"Name und Saison gelten für die ganze Liga. Alles andere ist freiwillig."`
    - Sichtbar bleiben: `Name der Liga` (`name`→`"Name der Liga"`), `Beschreibung (erscheint auf der öffentlichen Seite)`, `Saison (z. B. 2027) — leer lassen = alle Rennen zählen` (`name="currentSeason"`), Checkbox `Bewerbungen offen — die Liga erscheint im Bewerbungsformular`.
    - In `<details class="mb-3"><summary>Erweitert (nur bei Bedarf)</summary>…</details>` wandern: `sortOrder` („Anzeige-Reihenfolge — kleinere Zahl steht weiter oben"), `capacity` („Maximale Stammfahrer — leer = unbegrenzt"), `dropWorstResults` („Schlechteste Ergebnisse streichen — 0 = keines streichen"), `nextSeason` („Saison für Vorausbewerbungen"), Checkbox `countsTowardOverall` („Zählt in der Gesamtwertung — nur für Ligen ohne Teams") samt dem in Plan B2 ergänzten Hidden-Feld, Checkbox `applicationsOpenForNextSeason` („Vorausbewerbungen erlauben — nur wenn eine nächste Saison eingetragen ist"). Alle `name`-Attribute unverändert.
    - Aktionen-Panel: Titel `"Was möchtest du tun?"`; nur drei große Knöpfe oben: `Renn-Ergebnis eintragen` (primary), `Teams bilden` (outline-primary, `AdminLeague/Teams`), `Fahrer eintragen`-Sprunglink `#standings` (outline-secondary). Die übrigen Aktionen (Zurück zum Dashboard, Fahrer manuell registrieren, Fahrer-Transfer, Reserve-Daten prüfen, Stats neu berechnen) kommen in ein `<details><summary>Mehr Aktionen</summary>` darunter. Alle bestehenden `asp-*`-Links/Forms bleiben erhalten.
  - Keine neuen Tokens, keine Inline-Styles außer den bereits vorhandenen `style="width:56px"`-Muster-Tabellen; bestehende Klassennamen nicht umbenennen.
- [ ] **Step 4: Grün** — `--filter LeagueSetupHelperTests`, danach volle Suite inkl. `DesignContractTests`.
- [ ] **Step 5: Commit** — `feat: Liga-Assistent mit Schrittleiste und einfacher Sprache`

---

### Task 2: Teams-Seite als geführter 2-Fahrer-Dialog

**Files:**
- Modify: `Erdi-ERC/Views/Admin/Teams.cshtml`
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (nur Fehlertexte in `SaveTeam`/`DeleteTeam`, keine Logikänderung)
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerTeamsTests.cs` (nur wo Texte festgehalten werden; alle Verhaltens-Asserts bleiben)

**Interfaces:**
- Consumes: bestehende Aktionen `Teams(leagueId)`, `SaveTeam(leagueId, teamId, name, driver1, driver2)`, `DeleteTeam(teamId, leagueId)` — Signaturen unverändert.
- Produces: neue Seitentexte, die exakt in den Tests gespiegelt werden (siehe Step 3).

- [ ] **Step 1: Failing Tests schreiben / anpassen** — in `AdminLeagueControllerTeamsTests` für jede Ablehnung prüfen, dass `TempData["AdminMessage"]` exakt die neue Klartextmeldung enthält:
  - leerer Name: `"Bitte gib dem Team einen Namen."`
  - Name schon vergeben: `"Ein Team mit diesem Namen gibt es in dieser Liga schon. Wähle einen anderen Namen."`
  - zu lang: `"Der Teamname darf höchstens 128 Zeichen lang sein."`
  - gleicher Fahrer zweimal: `"Ein Team braucht zwei verschiedene Fahrer. Bitte wähle zwei unterschiedliche Fahrer."`
  - 3. Fahrer: `"Ein Team besteht aus genau zwei Fahrern."`
  - Fahrer unbekannt: `"Diesen Fahrer gibt es in dieser Liga nicht: {name}."`
  - Fahrer ist Ersatzfahrer: `"Ersatzfahrer können keinem Team zugeordnet werden: {name}."`
  - Fahrer schon in anderem Team: `"Dieser Fahrer ist schon in einem Team: {name}."`
  - Löschen mit Rennen: `"Das Team kann nicht gelöscht werden, weil es schon in Rennen gefahren ist."`
  - Team nicht gefunden: `"Das Team wurde nicht gefunden."`
- [ ] **Step 2: Rot** — `--filter AdminLeagueControllerTeamsTests`.
- [ ] **Step 3: Implementieren**
  - `AdminLeagueController` (`SaveTeam`/`DeleteTeam`): die Meldungen exakt wie in Step 1 setzen (Logik und Return-Pfade unverändert). Erfolgsmeldungen: `"Team '{Name}' gespeichert."`, `"Team '{Name}' gelöscht."`.
  - `Teams.cshtml`:
    - Kopf: HeroSubtitle/Lead `"So einfach geht's: 1. Teamnamen ausdenken. 2. Zwei Fahrer auswählen. 3. Speichern."`
    - „Neues Team" als prominente Karte oben (`id="team-neu"`): Label `Name des Teams` (Platzhalter `z. B. Boxenluder`), zwei Selects mit Labels `Fahrer 1` und `Fahrer 2`; Option `"— bitte wählen —"` mit `value=""`. Jedes Select listet nur freie Stammfahrer (nicht in einem Team, `driver1` und `driver2` in beiden Selects identisch). Stehen keine freien Fahrer zur Verfügung: statt der Selects ein Hinweis `"Alle Fahrer sind schon in Teams. Wenn du einen neuen Fahrer brauchst, trage ihn zuerst in der Liga ein."` + Link `Fahrer eintragen` auf `AdminLeague/EditLeague?id=…#standings` (Route `EditLeague` mit Controller `AdminLeagueManagement`, `asp-route-id="@Model.Id"`).
    - Unter der Karte die Liste aller Teams als Karten: je Team `Team: {Name}`, die beiden Fahrernamen als Text, Form zum Umbenennen/Zuordnen (gleiche Felder wie Neues Team, vorbelegt, `teamId` hidden) mit Button `Änderungen speichern`, und Löschen-Button `Team löschen` mit Bestätigung `"Team '{Name}' wirklich löschen? Das lässt sich nicht rückgängig machen."` (Razor-encoded, kein `Html.Raw`).
    - Bestehende `class`-Namen und Formularfeldnamen (`leagueId`, `teamId`, `name`, `driver1`, `driver2`) bleiben unverändert; die `data-*`-Attribute des Confirm-Schutzes bleiben.
- [ ] **Step 4: Grün** — Filter, dann volle Suite.
- [ ] **Step 5: Commit** — `feat: Teams-Seite als geführter Dialog in klarer Sprache`

---

### Task 3: Fahrer eintragen auf der Liga-Seite vereinfachen

**Files:**
- Modify: `Erdi-ERC/Views/Admin/EditLeague.cshtml` (nur der Bestenlisten-/Fahrer-Bereich)
- Test: `tests/Erdi-ERC.Tests/Frontend/DesignContractTests.cs` (nur falls nötig; keine verbotenen Muster einführen)

**Interfaces:**
- Consumes: bestehendes Formular `#standings-form` → `AdminLeague/SaveAllStandings` mit den indexgleichen Arrays `rowId`, `driver`, `driverNumber`, `team`, `isReserveDriver`, `reserveForDriver`, `pointsAdjustment`, `deleteRowIds`; `BulkAddStandings`-Form bleibt separat.
- Produces: keine neuen Controller-Aktionen, keine geänderten `name`-Attribute.

- [ ] **Step 1: Abschnitt umbauen (kein Unit-Test möglich; Build + DesignContractTests + Sichtprüfung)**
  - Panel-Überschrift `id="standings"` → `"2 · Fahrer eintragen"`, darunter ein Satz: `"Trage jeden Fahrer einmal ein. Name, Startnummer und ob er Ersatzfahrer ist. Das Team legst du im Schritt „Teams bilden" fest."` (In Alt-Ligen ohne Teams: letzter Satz `"Das Team wählst du direkt aus."`).
  - Die Zeile „neuen Fahrer hinzufügen" (`rowId=0`) wandert an den **Anfang** der Tabelle/des Formulars und wird als Karte „Neuen Fahrer hinzufügen" mit sichtbaren Feld-Labels gestaltet: `Name`, `Startnummer (freiwillig)`, `Ersatzfahrer?` (`Nein/Ja`), `Ersatz für (nur bei Ja)`; in Alt-Ligen zusätzlich `Team`. Die vorhandenen Inputs (`name="driver"`, `name="driverNumber"`, `name="isReserveDriver"`, `name="reserveForDriver"`, `name="team"`, `name="rowId"`) bleiben vollständig erhalten; der Speichern-Button `"Fahrer speichern"` bleibt am Ende des `#standings-form`.
  - Bestehende Fahrerzeilen: sichtbare Tabellen-Kopfzeilen in Klartext (`Fahrer`, `Nr.`, `Team`, `Ersatz?`, `Ersatz für`, `Punkte`, `Extra-Punkte (±)`, `Löschen`) bleiben; die Lösch-Checkbox bekommt ein sichtbares Label/Title `"Fahrer entfernen"` (nur Text/Titel ändern, `name="deleteRowIds"` bleibt).
  - Das „Fahrer importieren"-Formular (`BulkAddStandings`) liegt in `<details><summary>Mehrere Fahrer auf einmal eintragen</summary>` mit Beispielzeile `Max Müller; 33; Red Bull Racing` und bleibt in Alt-Ligen unverändert; in Team-Ligen Hinweis `"Das Team wird danach im Schritt „Teams bilden" zugeordnet."`
  - Alle `id`-/`class`-Attribute, die das bestehende JS (`js-driver-input`, `js-reserve-toggle`, `standings-form`, `driver-suggestions`) nutzt, bleiben erhalten.
- [ ] **Step 2: Prüfen** — `dotnet build` 0 Fehler, `dotnet test tests/Erdi-ERC.Tests --filter DesignContractTests`, volle Suite.
- [ ] **Step 3: Commit** — `feat: Fahrer eintragen auf der Liga-Seite einfacher gestalten`

---

### Task 4: Rennen eintragen in 4 klaren Schritten mit Vorschau

**Files:**
- Modify: `Erdi-ERC/Views/Admin/EnterRace.cshtml`
- Modify: `Erdi-ERC/wwwroot/css/site/06-pages-and-admin.css` (nur wenn nötig, bestehende Klassen bevorzugen)
- Test: `tests/Erdi-ERC.Tests/Frontend/DesignContractTests.cs` (muss grün bleiben)

**Interfaces:**
- Consumes: bestehende Feldnamen `leagueId`, `rowId`, `fastestLapDriver`, `date`, `track`, `pointsPercent`, `positions`, `qualiPositions`, `raceTimes`, `penaltySeconds`, `dnfDrivers`, `reserveDrivers`, `reserveMainDrivers`, `guestAssignments[i].*`, `teamCars[i].TeamId`, `teamCars[i].Car`; bestehende JS-Selektoren (`.race-position-select`, `.dnf-driver-check`, `#dnfList`, `.reserve-main-select`, `.guest-main-select`, `#enterRaceForm`).
- Produces: vier Abschnitts-Überschriften und ein Vorschau-Block `#racePreview` mit `aria-live="polite"`.

- [ ] **Step 1: Ansicht umbauen**
  - Abschnitt **„1 · Rennen"**: Datum & Uhrzeit, Strecke (Placeholder `z. B. Australien`), darunter `<details><summary>Rennen wurde vorzeitig beendet? (nur dann ändern)</summary>` mit dem bestehenden `pointsPercent`-Select und Satz `"Normal: 100 % — volle Punkte. Bei Abbruch nur 75 % oder 50 % wählen."`.
  - Abschnitt **„2 · Ergebnis"**: Satz `"Platz 1 ist der Sieger. Trage nur Fahrer ein, die ins Ziel gekommen sind. Für alle anderen nimmst du unten „Nicht ins Ziel"."` Die bestehende Positions-Tabelle bleibt (gleiche `name`-Felder, gleiche JS-Klassen); die drei Spalten `Quali`, `Zeit`, `Strafe` bleiben in der Tabelle, bekommen aber in der Kopfzeile `(optional)` und einen `<details>`-Hinweis nicht nötig — die Spalten sind Teil der Zeilen und bleiben sichtbar. DNF-Bereich: eigener Unterabschnitt `"Nicht ins Ziel (DNF)"` mit Satz `"Kreuze nur Fahrer an, die das Rennen nicht beendet haben."`; bestehende `<details class="field-group">`/`#dnfList` bleiben. Reserve-Zuordnung bekommt die Überschrift `"Ersatzfahrer war im Einsatz? (optional)"` und Satz `"Wähle, für welchen Stammfahrer der Ersatzfahrer gefahren ist."` (bestehende `<details>`-Mechanik bleibt). Gast-Zuordnung analog `"Gastfahrer war im Einsatz? (optional)"`.
  - Abschnitt **„3 · Auto je Team"** (bestehender TeamCars-Block, nur wenn `Model.Teams.Any()`): Satz `"Wähle, mit welchem Auto das Team in diesem Rennen gefahren ist. Beide Fahrer eines Teams fahren im selben Auto."`; Überschrift über dem Block `"3 · Auto je Team"`; Option `"— nicht erfasst —"`; Vorbelegung bleibt.
  - Abschnitt **„4 · Prüfen & Speichern"**: Karte mit `<div id="racePreview" aria-live="polite"></div>` und großer Submit-Knopf `"Ergebnis speichern"`. Bestehende versteckte Submit-Buttons (falls im JS erzeugt) bleiben funktional.
  - Neues Inline-Script (im bestehenden `@section Scripts`-Block am Ende): Funktion `updateRacePreview()` liest `date`, `track`, die `.race-position-select`-Werte in Reihenfolge ihrer Zeilen, die `.dnf-driver-check:checked`-Namen und die `teamCars[i].Car`-Selects und schreibt eine einfache Liste in `#racePreview`: `Strecke: …`, `Datum: …`, `Sieger: <erster gewählter Fahrer>`, `Ins Ziel: N Fahrer`, `Nicht ins Ziel: A, B` (oder `—`), `Autos: Team → Auto` (oder `—`). Listener auf `input`/`change` am `#enterRaceForm`. Beim `submit`: `submit`-Button deaktivieren und Text `"Wird gespeichert …"` setzen (Doppelklick-Schutz); das bestehende `form`/`submit`-Verhalten und `syncDisabledOptions`-Logik nicht brechen.
- [ ] **Step 2: Prüfen** — `dotnet build` 0 Fehler, `dotnet test tests/Erdi-ERC.Tests --filter DesignContractTests`, volle Suite; keine verbotenen Klassen/Styles.
- [ ] **Step 3: Commit** — `feat: Rennen eintragen in vier Schritten mit Vorschau`

---

### Task 5: Fehlermeldungen rund ums Rennen eintragen in einfacher Sprache

**Files:**
- Modify: `Erdi-ERC/Controllers/AdminLeagueController.cs` (`SaveEnteredRace`, `UpdateEnteredRace`, `TryValidateGuestAssignmentsAsync` Meldungen)
- Test: `tests/Erdi-ERC.Tests/Controllers/AdminLeagueControllerGuestValidationTests.cs` und `AdminLeagueControllerRaceFactorTests.cs` (nur Text-Asserts anpassen, Verhalten unverändert)

**Interfaces:**
- Consumes: `TempData["RaceError"]` wird in `EnterRace.cshtml` angezeigt; bestehende Meldungen.
- Produces: Klartextmeldungen:
  - fehlende Liga/Strecke: `"Bitte trage eine Strecke ein."`
  - Gast = eigener Hauptfahrer: `"Ein Gastfahrer kann nicht für sich selbst fahren."`
  - Gast-Hauptfahrer fehlt: `"Bitte wähle aus, für welchen Fahrer der Gast '{name}' fährt."`
  - Alle übrigen bestehenden Meldungen im Renn-Eintrag auf Jargon prüfen (keine Begriffe wie „Gast-Zuordnung", „Reserve-Override") und ebenso kurz umformulieren; Verhalten und Bedingungen nicht ändern.
- [ ] **Step 1: Tests auf neue Texte umstellen** (bestehende Verhaltens-Prüfungen behalten).
- [ ] **Step 2: Implementieren** — Meldungstexte im Controller ersetzen.
- [ ] **Step 3: Grün** — Filter + volle Suite.
- [ ] **Step 4: Commit** — `feat: Renn-Eintrag meldet Fehler in einfacher Sprache`

---

### Task 6: Volle Suite und Abschlussprüfung

- [ ] **Step 1:** `dotnet build` → 0 Fehler, keine neuen Warnungen.
- [ ] **Step 2:** `dotnet test tests/Erdi-ERC.Tests/Erdi-ERC.Tests.csproj` → alle Tests grün.
- [ ] **Step 3:** Gegen `Docs/design-state.md` prüfen: keine neuen Tokens/Fonts/Abhängigkeiten, keine verbotenen Klassen, `docs/design-state.md` Changelog um diese Einheit ergänzen (Datum 2026-12-21, Dateien `EditLeague.cshtml`, `Teams.cshtml`, `EnterRace.cshtml`, `LeagueSetupHelper.cs`, `_LeagueSetupSteps.cshtml`).
- [ ] **Step 4:** Commit etwaiger Fixes/Doku als `docs: …` / `fix: …`.
