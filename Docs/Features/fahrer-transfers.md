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
