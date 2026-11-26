---
datum: 2026-11-26
tags: [entwicklung, feature, admin, liga]
status: [offen]
---

# Fahrer-Transfers zwischen Ligen — Design

## Warum

Für die neue Saison wurden alle drei Ligen geklont und die alten archiviert. Damit
liegt das alte Roster in jeder neuen Liga schon vor. Auf- und Abstieg heißt jetzt nur
noch: eine Fahrer-Zeile aus Liga A entfernen und in Liga B anlegen. Heute geht das nur
per Hand über „löschen hier, neu eintragen dort" — fehleranfällig (Team, Nummer,
Ersatz-Status gehen verloren, Doppelzeilen entstehen).

Entscheidung aus dem Gespräch: **erst von Hand** über ein Transfer-Werkzeug; das
automatische Ausrechnen aus der Abschlusstabelle ist ausdrücklich als spätere Stufe
vorgemerkt, aber nicht Teil dieses Pakets.

## Ziele

- Eine Admin-Seite, die alle **aktiven** Ligen nebeneinander zeigt (Stamm- und
  Ersatzfahrer), und pro Fahrer ein Verschieben in eine andere aktive Liga anbietet.
- Beim Verschieben bleiben Name, Team, Nummer, Ersatz-Status (und `ReserveForDriver`)
  erhalten; Punkte/Siege/Ersatz-Statistik starten bei 0.
- Der Vorgang ist gegen Doppelzeilen und Nummernkollisionen abgesichert und landet
  nachvollziehbar im Audit-Log.

## Nicht-Ziele

- Keine automatische Berechnung von Auf-/Abstieg aus der Endtabelle.
- Kein öffentlicher „Wechsel"-Hinweis / keine News-Meldung (kann später kommen).
- Keine eigene Transfer-Historie-Tabelle — das Audit-Log (`AdminAuditLog`) ist der
  Beleg; die archivierten Tabellen belegen den Ausgangsstand.
- Kein Verschieben aus oder in **archivierte** Ligen (die sind schreibgeschützt).

## Datenmodell (heute)

- `League` — `Id`, `Name`, `SortOrder`, `IsArchived`, `CurrentSeason` …
- `DriverStanding` — `RowId`, `LeagueId`, `Position`, `Driver` (Text!), `Team`,
  `DriverNumber`, `Points`, `Wins`, `PointsAdjustment`, `IsReserveDriver`,
  `ReserveForDriver`, `ReserveStarts`, `ReservePointsForMain`.
- Ein Fahrer „existiert" nur als Zeile je Liga; dieselbe Person darf in mehreren
  Ligen stehen (`SaveStanding` prüft Duplikate nur innerhalb einer Liga).

**Deshalb braucht der Transfer keine Schema-Migration** — es ist ein Löschen +
Anlegen in einer Transaktion.

## Betrachtete Wege

1. **Knopf an jeder Roster-Zeile** in der bestehenden Liga-Ansicht — kleinster Aufwand,
   aber kein Überblick über alle Ligen; für einen ganzen Auf-/Abstiegsdurchgang
   umständlich (man springt zwischen drei Seiten).
2. **Ein Transfer-Bildschirm für alle Ligen** — *gewählt*. Alle aktiven Ligen auf einer
   Seite, Verschieben je Fahrer. Bester Überblick für genau den saisonalen Durchgang;
   überschaubarer Bau (eine View, ein Endpunkt).
3. **Saisonwechsel-Assistent** — tickt Auf-/Abstieg anhand der Endtabellen ab und wendet
   alles in einem Zug an. Näher an der späteren Automatik, aber deutlich mehr Arbeit und
   jetzt nicht nötig.

## Wie (Weg 2)

### Seite

`GET /AdminLeagueManagement/Transfers` → `Views/Admin/LeagueTransfers.cshtml`.
- Lädt alle `League` mit `IsArchived == false`, sortiert nach `SortOrder`, samt
  `Standings`.
- Darstellung: pro Liga eine Spalte/Karte; darin zuerst Stamm-, dann Ersatzfahrer.
  Jede Zeile: Name, Team, Nummer, ggf. Ersatz-Marker, und ein kleines Formular
  `<select name="targetLeagueId">` (alle *anderen* aktiven Ligen) + „Verschieben".
- Leere Ligen werden mit Hinweis angezeigt, nicht ausgeblendet.
- Einstieg: Link im Admin-Menü unter „Liga" und ein Knopf auf dem Liga-Dashboard.

### Endpunkt

`POST /AdminLeagueManagement/TransferStanding` (`[ValidateAntiForgeryToken]`),
Parameter `int rowId`, `string targetLeagueId`. Ablauf in einer Transaktion:

1. Quell-Zeile laden (tracked), Quelle + Ziel laden. Beide müssen existieren, aktiv
   sein und verschieden sein — sonst Abbruch mit Meldung.
2. **Doppelzeile:** existiert im Ziel bereits ein Fahrer mit gleichem Namen
   (trim, case-insensitiv)? → Abbruch mit klarer Meldung, nichts wird geändert.
3. **Nummer:** ist `DriverNumber` im Ziel schon vergeben? → Zeile wird trotzdem
   verschoben, aber **ohne Nummer**, mit Hinweis in der Meldung.
4. **Ersatz-Bezug:** `IsReserveDriver` bleibt. Existiert `ReserveForDriver` im Ziel
   nicht, wird der Bezug geleert (kein Hänger auf einen unbekannten Stammfahrer).
5. Neue `DriverStanding`-Zeile im Ziel: übernommene Felder, `Points = 0`,
   `Wins = 0`, `PointsAdjustment = 0`, `ReserveStarts = 0`,
   `ReservePointsForMain = 0`, `Position = (Ziel-Anzahl + 1)`.
6. Quell-Zeile entfernen; `SaveChanges`; `RebuildLeagueStandingsAsync` für Ziel
   (und Quelle, damit Positionen sauber bleiben); `_staticCache.InvalidateLeagues()`.
7. `_audit.LogAsync("TransferStanding", "DriverStanding", rowId, "Von=…, Nach=…, Fahrer=…, NummerMitgenommen=…")`.

Berechtigung: `AdminPermissions.LeagueStandings` (wie die übrige Fahrer-/Standings-
Verwaltung). Meldungen über `TempData["AdminMessage"]`, Redirect zurück auf `Transfers`.

### Bewusste Festlegungen

- **Team wandert mit.** Wer in der neuen Liga ein anderes Team braucht, ändert das
  danach in der normalen Fahrerliste — der Transfer erfindet keine Team-Zuordnung.
- **Duplikat bricht ab, Nummer nicht.** Ein doppelter Fahrername ist ein
  Identitätskonflikt (harter Fehler); eine belegte Nummer ist Kosmetik (weiches
  Ausweichen ohne Nummer).
- **Kein automatisches Punkte-Mitnehmen.** Das ist ein Saisonwechsel, keine
  laufende Meisterschaft.

### Betroffene Stellen

- `Controllers/AdminLeagueManagementController.cs` — `Transfers()` (GET) und
  `TransferStanding(...)` (POST).
- `Views/Admin/LeagueTransfers.cshtml` — neu.
- `Views/Admin/_AdminLayout.cshtml` — Navigationslink.
- ggf. `Views/Admin/Index.cshtml` / `EditLeague.cshtml` — Einstiegs-Link.
- Doku-Notiz unter `Docs/Features/` nach Umsetzung.

## Was der Bauende selbst entscheiden darf

- Genaue Optik der Spalten (bestehende Admin-Klassen wiederverwenden, keine neuen
  Design-Tokens).
- Ob das Verschieben zusätzlich eine Bestätigung (`confirm`) verlangt — ja, wenn die
  Zeile einen Ersatz-Bezug hatte.
- Ob nach dem Transfer auf `Transfers` oder auf die Ziel-Liga umgeleitet wird
  (Empfehlung: auf `Transfers` bleiben, damit man mehrere nacheinander verschiebt).

## Offen (nach diesem Paket)

- Automatische Auf-/Abstiegsberechnung aus der Abschlusstabelle (spätere Stufe).
- Öffentliche Wechsel-Meldung / News.
