using Erdi_ERC.Models;

namespace Erdi_ERC.Helpers;

/// <summary>Eine Zeile der Teamwertung (Teams-Modus einer Liga).</summary>
public class TeamStandingRow
{
    public int? TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public List<string> Drivers { get; set; } = new();
    public decimal Points { get; set; }
    public int P1 { get; set; }
    public int P2 { get; set; }
    public int P3 { get; set; }
    public int Top5 { get; set; }
    public int Top10 { get; set; }
    public int? Best { get; set; }
    public int Podium { get; set; }
    public int Dnf { get; set; }
    public int Events { get; set; }
}

/// <summary>
/// Teamwertung bei vorhandenen <see cref="Team"/>-Einträgen einer Liga: Buckets per
/// <c>TeamId</c> plus „Ohne Team"-Bucket. Stats-Semantik wie die bisherige
/// Constructors-Tabelle in <c>LeagueResults.cshtml</c> (Punkteskala + <see cref="RacePointsFactor"/>).
/// </summary>
public static class TeamStandingsHelper
{
    public static List<TeamStandingRow> Compute(
        IReadOnlyCollection<Team> teams,
        IReadOnlyCollection<DriverStanding> standings,
        IEnumerable<RaceResult> races,
        int[] pointMap)
    {
        var lookup = new RaceTeamLookup(standings);
        var rowsById = teams.ToDictionary(t => t.Id, t => new TeamStandingRow { TeamId = t.Id, TeamName = t.Name });
        var raceIdsById = new Dictionary<int, HashSet<int>>();
        TeamStandingRow? noTeamRow = null;
        HashSet<int>? noTeamRaceIds = null;

        (TeamStandingRow Row, HashSet<int> RaceIds) BucketFor(int? teamId)
        {
            if (teamId is null || !rowsById.TryGetValue(teamId.Value, out var row))
            {
                noTeamRow ??= new TeamStandingRow { TeamId = null, TeamName = ConstructorTeamHelper.NoTeamLabel };
                noTeamRaceIds ??= new HashSet<int>();
                return (noTeamRow, noTeamRaceIds);
            }
            if (!raceIdsById.TryGetValue(teamId.Value, out var raceIds))
            {
                raceIds = new HashSet<int>();
                raceIdsById[teamId.Value] = raceIds;
            }
            return (row, raceIds);
        }

        foreach (var race in races)
        {
            foreach (var fin in race.Finishes)
            {
                if (string.IsNullOrWhiteSpace(fin.Driver)) continue;
                var (bucket, raceIds) = BucketFor(RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, fin.Driver));
                raceIds.Add(race.RowId);

                if (fin.Position > 0)
                {
                    bucket.P1 += fin.Position == 1 ? 1 : 0;
                    bucket.P2 += fin.Position == 2 ? 1 : 0;
                    bucket.P3 += fin.Position == 3 ? 1 : 0;
                    bucket.Top5 += fin.Position <= 5 ? 1 : 0;
                    bucket.Top10 += fin.Position <= 10 ? 1 : 0;
                    bucket.Podium += fin.Position <= 3 ? 1 : 0;
                    bucket.Best = bucket.Best is null ? fin.Position : Math.Min(bucket.Best.Value, fin.Position);

                    var basePoints = fin.Position <= pointMap.Length ? pointMap[fin.Position - 1] : 0;
                    bucket.Points += RacePointsFactor.Apply(basePoints, race.PointsPercent);
                }
                else
                {
                    bucket.Dnf++;
                }
            }
        }

        var allRows = rowsById.Values.ToList();
        if (noTeamRow is not null) allRows.Add(noTeamRow);

        foreach (var row in allRows)
        {
            row.Drivers = standings
                .Where(s => s.TeamId == row.TeamId && !s.IsReserveDriver)
                .Select(s => s.Driver)
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(d => d)
                .ToList();
            row.Events = row.TeamId is null
                ? noTeamRaceIds?.Count ?? 0
                : raceIdsById.TryGetValue(row.TeamId.Value, out var raceIds) ? raceIds.Count : 0;
        }

        return allRows
            .Where(r => ConstructorTeamHelper.IsVisibleConstructor(r.TeamName, r.Points))
            .OrderByDescending(r => r.Points)
            .ThenByDescending(r => r.P1)
            .ThenByDescending(r => r.P2)
            .ThenByDescending(r => r.P3)
            .ThenBy(r => r.TeamName)
            .ToList();
    }

    /// <summary>Gespeichertes Auto des Teams in diesem Rennen oder null (leer = nicht erfasst).</summary>
    public static string? ResolveCarForTeam(RaceResult race, int? teamId)
    {
        if (teamId is null) return null;
        var car = race.TeamCars.FirstOrDefault(c => c.TeamId == teamId.Value)?.Car;
        return string.IsNullOrWhiteSpace(car) ? null : car.Trim();
    }
}
