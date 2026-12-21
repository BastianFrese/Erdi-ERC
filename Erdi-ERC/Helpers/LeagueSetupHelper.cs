namespace Erdi_ERC.Helpers;

/// <summary>Ein Schritt der Einrichtungs-Leiste auf der Liga-Seite.</summary>
public sealed record LeagueSetupStep(
    string Key,
    string Title,
    string Description,
    bool IsDone,
    string ActionUrl,
    string ActionLabel);

/// <summary>
/// Baut die vier Einrichtungsschritte einer Liga in fester Reihenfolge:
/// Name/Saison, Fahrer, Teams, Rennen.
/// </summary>
public static class LeagueSetupHelper
{
    public static List<LeagueSetupStep> Build(
        bool isArchived,
        int mainDriverCount,
        int teamCount,
        int driversWithoutTeam,
        int raceCount,
        bool hasCurrentSeason,
        Func<string, string> urlFor)
    {
        _ = isArchived; // Archivierte Ligen blenden die Leiste in der View aus.

        return new List<LeagueSetupStep>
        {
            new(
                Key: "basis",
                Title: "Name und Saison",
                Description: hasCurrentSeason
                    ? "Name und Saison sind gesetzt."
                    : "Trage ein, welche Saison gerade läuft (z. B. 2027).",
                IsDone: hasCurrentSeason,
                ActionUrl: "#liga-details",
                ActionLabel: "Namen und Saison eintragen"),
            new(
                Key: "fahrer",
                Title: "Fahrer eintragen",
                Description: mainDriverCount > 0
                    ? $"{mainDriverCount} Fahrer sind eingetragen."
                    : "Trage zuerst die Fahrer ein, die mitspielen.",
                IsDone: mainDriverCount > 0,
                ActionUrl: "#standings",
                ActionLabel: "Fahrer eintragen"),
            new(
                Key: "teams",
                Title: "Teams bilden",
                Description: teamCount > 0 && driversWithoutTeam == 0
                    ? $"{teamCount} Teams sind fertig — jeder Fahrer hat ein Team."
                    : driversWithoutTeam > 0
                        ? $"{driversWithoutTeam} Fahrer haben noch kein Team."
                        : "Lege Teams mit je zwei Fahrern an.",
                IsDone: teamCount > 0 && driversWithoutTeam == 0,
                ActionUrl: urlFor("teams"),
                ActionLabel: "Teams bilden"),
            new(
                Key: "rennen",
                Title: "Rennen eintragen",
                Description: raceCount > 0
                    ? $"{raceCount} Rennen sind eingetragen."
                    : "Trage das erste Rennergebnis ein.",
                IsDone: raceCount > 0,
                ActionUrl: urlFor("rennen"),
                ActionLabel: "Rennen eintragen"),
        };
    }
}
