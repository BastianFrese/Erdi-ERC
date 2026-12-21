---
datum: 2026-12-21
tags: [feature, entwicklung, doku, erdi-erc]
status: [offen]
---

# Team-Brainstorming: Hilfe für Endnutzer + Ligabetrieb ohne Altdaten

Ergebnis von drei parallelen Agenten (21.12.2026): Enduser-Hilfe, technischer Cache-/Daten-Audit, Produkt-/Prozess-Lücken Ligabetrieb. **Nichts davon ist umgesetzt — reine Ideensammlung.**

## 1. Enduser-Hilfe erweitern (bestehend: `_PublicTutorial.cshtml`)

1. **★ „Hilfe zu dieser Seite“-Drawer statt nur Tutorial** — ?-Button öffnet Menü: „Rundgang starten“, „Hilfe zu dieser Seite“, „Glossar“, „FAQ“. Tutorial bleibt ein Modus im Drawer. Aufwand M.
2. **★ Glossar mit Suche + Inline-„?“-Hotspots** an Fachbegriffen (Teamwertung, Constructors, Drop-Worst, Ersatzfahrer, Fahrerlevel/XP, Setup-Freigabe) in Results, Constructors, DriverLevels, Ewige Liste, Apply, TrackSetups (`<button class="help-term" data-help-term="…">`). Aufwand M.
3. **★ Touren für weitere Seiten** — Racing Hub/Erdi10, RaceCalendar, RaceDetail, Setups, Community/Events, Profile, MyApplication, Launcher, Reservefahrer-Börse. Aufwand S–M.
4. **Empty-States mit Hilfe-Link** — Setups, Reserve-Börse, Events, MyApplication, DriverLevels, AllRaces. Aufwand S.
5. **„Gesehen“-Gedächtnis + Ersteinsteiger-Checkliste** — localStorage-Key `erc.pubtut.seen`; Checkliste (Konto, Liga finden, Ergebnisse lesen, Setup holen, Bewerbung). Aufwand S.
6. **FAQ durchsuchbar** — bestehende `Home/Faq.cshtml` im Drawer durchsuchen/verlinken (`faq-collapse-i`). Aufwand S.
7. **Hilfe für eingeloggte Abläufe** — Meine Bewerbungen, Setup-Freigaben/Consent, Profilfelder (Ingame-/EA-Name), Login-Hürden. Aufwand M.
8. **Mobile & Barrierefreiheit** — FAB nicht mit Sticky-Strip/Countdown überlappend, Drawer als Bottom-Sheet, `aria-live`, Touch-Ziele ≥44 px. Aufwand S.
9. **Direktlinks in die Hilfe** (`#hilfe/…` oder `?help=`) — aus Discord/News teilbar; `open(startId)` existiert schon. Aufwand S.
10. **Hilfe-Kontext aus Admin/News** — `data-tutorial-open` + `data-tutorial-step` in News/Pit Box nutzen. Aufwand S.

**Top 3 zuerst:** 1 Drawer · 2 Glossar + Hotspots · 3 weitere Seiten-Touren.

## 2. Homepage-Datenfrische — Code-Audit (Gaps)

1. **`home-index:v1` wird nirgends invalidiert** (`Services/HomeIndexDataService.cs:49-94`) → Startseite bis 60 s alt nach jeder Änderung. Ebenso `layout-data:v2` (30 s, `LayoutDataService.cs:15`) und `stream-schedule:next:v1` (60 s, `StreamScheduleQueryService.cs:20`).
2. **`RecalculateAsync` leert nur 2 von 9 Caches** (`Controllers/AdminLeagueController.cs:44-49`): nicht home-index, layout, ewige-liste (2 min), driver-cards/-levels (5 min), profile-history (2 min). `ResortStandings` (`:498`), `SaveTeam`/`DeleteTeam` (`:156,193`) invalidieren fast nichts.
3. **Community/Kalender/DOTD/Settings invalidieren gar nichts**: News/Giveaways/Streams/Events (`AdminCommunityController.cs:83,180,248,367,430,606,689`), RaceCalendar (`AdminRaceCalendarController.cs:95,180,214,228`), DOTD-Close (`DotdVoteService.cs:200`), ToggleAppDownload (`AdminController.cs:80`).
4. **Telemetrie-Promotion** (`PendingRacePromotionService.cs:204-210`): nur `InvalidateLeagues()` innerhalb der Transaktion; kein Overall-Constructors, kein Public-Cache, Eviction vor Commit.
5. **UpdateLeague/Clone/Clear/Rebuild** (`AdminLeagueManagementController.cs:301,629-661`): Ewige-Cache fehlt bei Rename/Clone; `static:leagues` fehlt bei Clear/Rebuild.
6. **OutputCache/Response-Cache**: `UseOutputCache()` vor `UseRouting()`/`UseAuthentication()` (`Program.cs:825`) → Policies greifen nicht; bei Fix User-/Cookie-Leak beachten; `/api/telemetry/standings` 2 min ohne Eviction.
7. **Zeit-/Selektionslogik**: `HomeIndexDataService.cs:113-124` mischt `DateTime.Today` und `DateTime.Now`; `RacesController.cs:304-310` verlinkt Legs ohne Saison; Home `raceCount`/`LastWinners` und Ewige Liste ignorieren `CurrentSeason` anders als `StatsService`/`OverallConstructors`.

### Zieldesign (klein, pragmatisch)

Ein zentraler **`IPublicDataInvalidator`** (Scoped):
- **Ein Cancellation-Token** (Singleton-`CancellationTokenSource` + `CancellationChangeToken` an alle Public-Cache-Einträge): Invalidieren tauscht Token → leert home-index, layout, stream, overall, leagues, ewige, driver-cards/levels, profile-history in einem Schritt.
- `EvictByTagAsync("public")` für OutputCache.
- Aufruf einheitlich: am einfachsten `AppDbContext.SaveChangesAsync`-Override/Hook nach Commit (erfasst Controller, Services, PendingRacePromotion, DOTD automatisch) oder in `RecalculateAsync` + allen Admin-POSTs.
- OutputCache entweder entfernen oder nach `UseRouting` verschieben + `VaryByValue(User.Identity.IsAuthenticated)` + Eviction.

### Top-5-Sofortfixes

1. `IStaticDataCache.InvalidatePublicData()` (alle Keys + OutputCache-Tag) aus `RecalculateAsync`.
2. `PendingRacePromotionService.cs:205`: Overall + Public-Invalidierung **nach** `tx.CommitAsync()`.
3. Community/Kalender/DOTD/AppDownload: Public-Invalidierung anhängen.
4. `UpdateLeague`/Clone/Clear/Rebuild: Ewige- + League-Cache ergänzen.
5. `HomeIndexDataService` auf `DateTime.Now` vereinheitlichen, Renn-Link saisongenau, OutputCache-Reihenfolge klären.

## 3. Ligabetrieb — fehlende Fähigkeiten

### Must-have
- **M1 Zentrale Public-Cache-Invalidierung** (siehe §2) — größter Hebel.
- **M2 Saison-Konsistenz**: `RaceWeekendLeg` braucht `Season` (Migration + EditRace-Auswahl); Rennen/Kalender/Home saisonfiltern; `Season` gegen `CurrentSeason` validieren (Save/Update/Promote); `UpdateEnteredRace` darf `Season` ändern.
- **M3 Saisonwechsel-Workflow statt CloneLeague-Falle**: Clone kopiert `CurrentSeason`/`NextSeason` unverändert (`AdminLeagueManagementController.cs:168`). Ein „Neue Saison“-Service: neue Season aus `NextSeason`/+1 vorschlagen, `NextSeason` leeren, Legs kopieren/archivieren, Quelle archivieren + Snapshot, Warnung bei gleicher/leerer Season.
- **M4 Schreibsperre für archivierte Ligen** in allen Admin-Aktionen (`SaveEnteredRace`, `UpdateEnteredRace`, `DeleteRace`, `Undo`, `SaveStanding`, `Transfer`, `SaveTeam`, `UpdateLeague`).
- **M5 Validierung + Transaktion im Renn-Eintrag**: gemeinsamer `RaceEntryValidator` (auch in `PromoteAsync`), `SaveEnteredRace` in Transaktion, `SaveRace` nutzt `race.LeagueId` statt Formular-`leagueId`.

### Should-have
- **S1 „Stand“-Zeitstempel** (`HomeIndexData.BuiltAt`, „Stand: TT.MM. HH:mm“ auf `/`, Results, LeagueResults) + Admin-Link „Startseite ansehen“ (Cache-Bypass).
- **S2 Admin-Gesundheitscheck „Ligabetrieb“** auf `/Admin`: fehlende `CurrentSeason`, 0 Rennen in Saison, Rennen ohne/falsche Season, Zukunftsdatum, alte Legs, offene Pending-Telemetrie, Standings älter als letztes Rennen, leere Ligen — mit Deep-Links.
- **S3 Draft/Test-Sichtbarkeit** (`League.IsPublic`/`IsTest` + Migration) — Probier-/Testligen standardmäßig nicht öffentlich; Badge „Vorschau/Test“.
- **S4 Ewige Liste als Single Source of Truth** — Rename/Straf-Rebuild invalidieren Ewige-Cache; Legacy-XLSX nur Import + Abweichungs-Hinweis.

### Nice-to-have
- **N1** Automatik nach Telemetrie-Promote: Rebuild + Invalidierung + Discord-Hinweis „bitte Startseite prüfen“.
- **N2** Undo auch für Bearbeitungen (Snapshot vor `UpdateEnteredRace`).
- **N3** Integrationstest „Homepage == DB“ inkl. Cache-Invalidierung nach Race-Save.

**Top 5 zuerst:** M1 Cache-Invalidierung · M2 Saison-Konsistenz · M3 Saisonwechsel · M5 Renn-Validierung · M4 Archiv-Sperre.

## 4. Vorgeschlagene Reihenfolge (wenn umgesetzt wird)

1. **Frische-Sprint:** Top-5-Sofortfixes aus §2 + M1 + N3 (Test „Homepage == DB“) — damit stehen nie wieder Altdaten auf `/` & Co.
2. **Ligabetrieb-Sprint:** M2, M4, M5, M3, S2 (Gesundheitscheck).
3. **Help-Sprint:** Drawer + Glossar/Hotspots + restliche Seiten-Touren + Empty-State-Hilfen.
