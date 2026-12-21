---
datum: 2026-12-21
tags: [feature, erdi-erc]
status: [offen]
---

# Zweier-Teams mit Auto je Rennen — Design

Grundlage: Brainstorm 2026-12-21 (Bastian). Geprüft gegen `origin/master` (`b8ced8c`, 2026-12-03).

## Ziel

- Fahrer bilden je Liga feste **Zweier-Teams** mit eigenem Namen (z. B. „Boxenluder").
- Die **Teamwertung** ersetzt die Constructors' Championship (die heute nur nach dem
  Textfeld `DriverStanding.Team` gruppiert, in dem bisher der Auto-Hersteller steht).
- Jedes Team fährt pro Rennen in **genau einem Auto** (F1-Team aus `F1TeamsHelper`,
  z. B. Mercedes, Alpine, Cadillac). Das Auto wird beim Eintragen des Rennens einmal
  pro Team gewählt und ist auf der Liga-Ergebnisseite bei jedem Rennen sichtbar.
- **Ersatzfahrer** holen Punkte für das Team des Hauptfahrers, den sie vertreten
  (bestehende Zuordnung: Standard `ReserveForDriver` bzw. Renn-Override).

## Nicht-Ziele

- Keine Marken-/Auto-Wertung (Auto-Hersteller).
- Kein Auto pro einzelnem Fahrer.
- Alte und archivierte Ligen bleiben inhaltlich unverändert.

## Entscheidungen

- **Ansatz A**: eigene Team-Tabelle, `TeamId` am Fahrer, Auto je Rennen und Team.
- Ersatzfahrer zählen fürs Team des vertretenen Hauptfahrers.
- Constructors' Championship wird durch die Teamwertung ersetzt.

### Nachgereicht (Freigabe 2026-12-21, alle 5 bestätigt)

1. **Ligaübergreifende Constructors-Seite** (`/Races/Constructors`,
   `OverallConstructorsService`): Ligen im Team-Modus zählen dort nicht mit
   (`CountsTowardOverall` bzw. Flag), die Seite bleibt reine Auto-Wertung.
2. **Neue Saison klonen** (`CloneLeague`): kopiert `Teams` samt `TeamId`-Zuordnung
   in die neue Liga.
3. **Umschaltung**: Die Teamwertung gilt, sobald die Liga **mindestens ein Team** hat.
   Finishes von Fahrern ohne auflösbare `TeamId` landen in der Zeile „Ohne Team"
   (wie heute), damit keine Punkte verschwinden.
4. **Team-Feld in EditLeague**: Alt-Ligen ohne Teams behalten das Freitextfeld.
   Ligen mit Teams zeigen den Teamnamen nur an; Schreiben von `Team` wird dort
   serverseitig gesperrt, gepflegt wird auf der Teams-Seite.
5. **Teamwechsel innerhalb der Liga**: Die Wertung zählt den aktuellen Kader — alte
   Rennen wandern mit zum neuen Team (wie bisher beim Textfeld). Kein Snapshot pro
   Rennen/Fahrer.
6. **Kleinigkeit (eigene Entscheidung)**: Teams haben **max.** 2 Stammfahrer und dürfen
   kurzzeitig 1 haben (z. B. nach Transfer); wer zum Ersatzfahrer umgeschaltet wird,
   verliert seine `TeamId`.

## Datenmodell

| Tabelle / Feld | Inhalt |
|---|---|
| `Teams` (neu) | `Id`, `LeagueId` (FK → `Leagues`), `Name`. Name je Liga eindeutig (case-insensitive). |
| `DriverStanding.TeamId` (neu) | `int?`, FK → `Teams`, `OnDelete SetNull`. So hängen die Stammfahrer am Team; **max. 2 Stammfahrer** pro Team (UI + Server-Prüfung). |
| `RaceTeamCars` (neu) | `Id`, `RaceResultId` (FK → `RaceResults.RowId`, Cascade), `TeamId` (FK → `Teams`, Cascade), `Car` (string, Name aus `F1TeamsHelper.Teams`, leer = nicht erfasst). Unique `(RaceResultId, TeamId)`. |
| `DriverStanding.Team` (Text, bleibt) | **Anzeige-Cache**: Die Teams-Pflege schreibt den Teamnamen beim Zuordnen und Umbenennen auf die Fahrer. Bestehende Seiten (Profilkarten, Community, Ewige Liste, Startseite), die `s.Team` lesen, zeigen dadurch automatisch den neuen Teamnamen. Quelle der Wahrheit für die Wertung ist `TeamId`. |

Migration `AddTeamsAndRaceCars`; bestehende Zeilen bleiben unberührt.

Team-Auflösung eines Fahrers in einem Rennen: gleiche Reihenfolge wie heute in
`RaceTeamHelper.ResolveTeamForRaceDriver` (Renn-Ersatz-Zuordnung → Gast-Hauptfahrer →
eigene Zeile → `ReserveForDriver`-Fallback), aber Ziel ist die `TeamId` des aufgelösten
Hauptfahrers. Neuer Helper `ResolveTeamIdForRaceDriver`.

## Admin

1. **Team-Verwaltung** — neue Seite Admin → Liga → Teams (`/AdminLeague/Teams?leagueId=…`):
   Team anlegen (Name), genau 2 Stammfahrer der Liga zuordnen, umbenennen, löschen.
   Ein Fahrer kann nur in einem Team sein. Löschen nur, wenn keine `RaceTeamCars` für das
   Team existieren (sonst Meldung, Historie bleibt erhalten).
2. **EditLeague**: Die Team-Spalte zeigt den Teamnamen aus `TeamId` statt eines
   Freitextfelds; zugeordnet wird nur noch auf der Teams-Seite.
3. **Fahrer-Transfers**: Beim Wechsel in eine andere Liga wird `TeamId` geleert und der
   Text-Cache `Team` blank gesetzt (Ziel-Liga hat eigene Teams).
4. **EnterRace**: neuer Abschnitt „Auto je Team" — ein Auswahlfeld pro Team der Liga
   (Optionen: `F1TeamsHelper.Teams` + „–"), beim Bearbeiten vorbelegt. Speichern legt
   `RaceTeamCars` an/aktualisiert oder löscht die Zeile beim Leeren. Rennen löschen räumt
   per Cascade auf; der Undo-Pfad (`RaceUndoEntries`) wird geprüft und umfasst die
   Auto-Zeilen.

## Wertung und Anzeige

- **LeagueResults**: Constructors' Championship wird zur **Teamwertung** — Spalten wie
  heute (Pos, Team, PTS, GAP, P1/P2/P3/Top5/Top10/Best/Podium/DNF/Events), unter dem
  Teamnamen die beiden Fahrer verlinkt. Punkte = Summe der Fahrerpunkte je Rennen mit
  derselben Punkteskala, `PointsPercent` und Zuordnung wie bei der heutigen
  Constructors-Tabelle (Drop-Worst wirkt hier nicht, wie bisher).
- **Fallback**: Ligen ohne `Teams`-Einträge (alt/archiviert) zeigen die bisherige
  Constructors-Tabelle unverändert.
- **Auto je Rennen**:
  - Renn-Detailseite: in jeder Ergebniszeile steht das Auto des Teams (Badge/Farbe/Logo
    aus `F1TeamsHelper.GetTeamByName`).
  - LeagueResults bei den einzelnen Rennen: Auto des Teams sichtbar.
- **Community Teams** (`/Community/Teams`): zeigt über den Text-Cache künftig die
  Zweier-Teams; F1-Farbe/Logo nur, wenn der Teamname zufällig ein F1-Name ist (Alt-Ligen).

## Tests

- Team anlegen mit 2 Fahrern; 3. Fahrer abgelehnt; Fahrer in zwei Teams abgelehnt.
- Teamwertung: Summe beider Fahrer; Ersatzfahrer mit Renn-Override zählt ins Team des
  Hauptfahrers; Gastfahrer zählt ins Team des Hauptfahrers.
- Auto je Rennen speichern, ändern, leeren; Unique-Constraint.
- LeagueResults: neue Teamwertung bei vorhandenen Teams, Fallback ohne Teams.
- Transfer leert `TeamId` und `Team`.
- Volle Suite: `dotnet test tests/Erdi-ERC.Tests`.

## Annahmen

- Teams gelten je Liga (nicht ligaübergreifend) und bleiben über Saisons der Liga bestehen.
- Ein Auto muss nicht zwingend gewählt werden (leer = nicht erfasst).
- Auto-Farbe/Logo auf der Seite = F1-Team aus `F1TeamsHelper`, nicht die Teamfarbe des
  Zweier-Teams (eigene Teamfarben sind nicht Teil dieses Designs).
