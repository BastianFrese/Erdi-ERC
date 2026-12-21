using Erdi_ERC.Helpers;
using Erdi_ERC.Models;
using Xunit;

namespace Erdi_ERC.Tests.Helpers;

/// <summary>
/// Tests für die Teamwertung (<see cref="TeamStandingsHelper.Compute"/>): Punkte = Summe der
/// Fahrerpunkte je Rennen inkl. Reserve-/Gast-Zuordnung, Stats wie die bisherige
/// Constructors-Tabelle, „Ohne Team"-Regel und Team-Auto-Lookup.
/// </summary>
public class TeamStandingsHelperTests
{
    private static readonly int[] PointMap = { 25, 18, 15 };

    private static Team Team(int id, string name) => new() { Id = id, LeagueId = "l1", Name = name };

    private static DriverStanding Standing(string driver, int? teamId, bool isReserve = false) => new()
    {
        Driver = driver,
        TeamId = teamId,
        IsReserveDriver = isReserve
    };

    private static RaceResult Race(int rowId, params (string Driver, int Position)[] finishes) => new()
    {
        RowId = rowId,
        LeagueId = "l1",
        Date = DateTime.UtcNow.AddDays(rowId),
        Track = $"R{rowId}",
        Finishes = finishes.Select(f => new RaceFinish { Driver = f.Driver, Position = f.Position }).ToList()
    };

    [Fact]
    public void Compute_sumsBothDriversAndTracksAllStats()
    {
        var teams = new[] { Team(1, "Team A"), Team(2, "Team B") };
        var standings = new[]
        {
            Standing("A1", 1),
            Standing("A2", 1),
            Standing("B1", 2)
        };
        var races = new[]
        {
            Race(1, ("A1", 1), ("A2", 2), ("B1", 3)),
            Race(2, ("A1", 0), ("B1", 2), ("A2", 3))
        };

        var rows = TeamStandingsHelper.Compute(teams, standings, races, PointMap);

        Assert.Equal(2, rows.Count);

        var a = rows[0];
        Assert.Equal(1, a.TeamId);
        Assert.Equal("Team A", a.TeamName);
        Assert.Equal(new[] { "A1", "A2" }, a.Drivers);
        Assert.Equal(58m, a.Points); // 25 + 18 + 15
        Assert.Equal(1, a.P1);
        Assert.Equal(1, a.P2);
        Assert.Equal(1, a.P3);
        Assert.Equal(3, a.Top5);
        Assert.Equal(3, a.Top10);
        Assert.Equal(1, a.Best);
        Assert.Equal(3, a.Podium);
        Assert.Equal(1, a.Dnf);
        Assert.Equal(2, a.Events);

        var b = rows[1];
        Assert.Equal(2, b.TeamId);
        Assert.Equal("Team B", b.TeamName);
        Assert.Equal(new[] { "B1" }, b.Drivers);
        Assert.Equal(33m, b.Points); // 15 + 18
        Assert.Equal(0, b.P1);
        Assert.Equal(1, b.P2);
        Assert.Equal(1, b.P3);
        Assert.Equal(2, b.Top5);
        Assert.Equal(2, b.Top10);
        Assert.Equal(2, b.Best);
        Assert.Equal(2, b.Podium);
        Assert.Equal(0, b.Dnf);
        Assert.Equal(2, b.Events);
    }

    [Fact]
    public void Compute_appliesPointsPercentFactor()
    {
        var teams = new[] { Team(1, "Team A") };
        var standings = new[] { Standing("A1", 1), Standing("A2", 1) };
        var race = Race(1, ("A1", 1), ("A2", 2));
        race.PointsPercent = 50;

        var rows = TeamStandingsHelper.Compute(teams, standings, new[] { race }, PointMap);

        Assert.Single(rows);
        Assert.Equal(21.5m, rows[0].Points); // 12,5 + 9
    }

    [Fact]
    public void Compute_driverWithoutTeamWithPoints_getsOhneTeamRow()
    {
        var teams = new[] { Team(1, "Team A") };
        var standings = new[] { Standing("A1", 1), Standing("X", null) };
        var races = new[] { Race(1, ("X", 1)) };

        var rows = TeamStandingsHelper.Compute(teams, standings, races, PointMap);

        Assert.Equal(2, rows.Count);
        var ohno = rows[0];
        Assert.Null(ohno.TeamId);
        Assert.Equal(ConstructorTeamHelper.NoTeamLabel, ohno.TeamName);
        Assert.Equal(25m, ohno.Points);
        Assert.Equal(new[] { "X" }, ohno.Drivers);

        var a = rows[1];
        Assert.Equal(1, a.TeamId);
        Assert.Equal(0m, a.Points);
    }

    [Fact]
    public void Compute_driverWithoutTeamWithZeroPoints_hasNoOhneTeamRow()
    {
        var teams = new[] { Team(1, "Team A") };
        var standings = new[] { Standing("A1", 1), Standing("X", null) };
        // P4 liegt außerhalb der Test-Punkteskala → 0 Punkte
        var races = new[] { Race(1, ("X", 4), ("A1", 0)) };

        var rows = TeamStandingsHelper.Compute(teams, standings, races, PointMap);

        Assert.Single(rows);
        Assert.Equal(1, rows[0].TeamId);
    }

    [Fact]
    public void Compute_reserveWithOverride_countsForMainDriversTeam()
    {
        var teams = new[] { Team(1, "Team A") };
        var standings = new[]
        {
            Standing("A1", 1),
            Standing("R1", null, isReserve: true),
            Standing("StammImTeamReserveFlag", 1, isReserve: true)
        };
        var race = Race(1, ("R1", 1));
        race.ReserveAssignments.Add(new RaceReserveAssignment { ReserveDriver = "R1", MainDriver = "A1" });

        var rows = TeamStandingsHelper.Compute(teams, standings, new[] { race }, PointMap);

        Assert.Single(rows);
        Assert.Equal(1, rows[0].TeamId);
        Assert.Equal(25m, rows[0].Points);
        // Reservefahrer erscheinen nicht in der Fahrerliste des Teams.
        Assert.Equal(new[] { "A1" }, rows[0].Drivers);
    }

    [Fact]
    public void Compute_unknownTeamIdFallsIntoOhneTeam()
    {
        // Standing verweist auf eine TeamId, die in der übergebenen Team-Liste nicht existiert.
        var teams = new[] { Team(1, "Team A") };
        var standings = new[] { Standing("X", 99) };
        var races = new[] { Race(1, ("X", 1)) };

        var rows = TeamStandingsHelper.Compute(teams, standings, races, PointMap);

        Assert.Equal(2, rows.Count);
        Assert.Null(rows[0].TeamId);
        Assert.Equal(ConstructorTeamHelper.NoTeamLabel, rows[0].TeamName);
        Assert.Equal(25m, rows[0].Points);
        Assert.DoesNotContain(rows, r => r.TeamId == 99);
    }

    [Fact]
    public void Compute_sortsByPointsThenP1ThenP2ThenP3ThenName()
    {
        var teams = new[] { Team(1, "Team A"), Team(2, "Team B"), Team(3, "Team C") };
        var standings = new[] { Standing("A1", 1), Standing("B1", 2), Standing("C1", 3) };
        var races = new[] { Race(1, ("A1", 1), ("B1", 2), ("C1", 1)) };
        // P1 und P2 geben je 10 Punkte: A1 und C1 gleichauf (P1=1), B1 knapp dahinter (P2=1).
        int[] map = { 10, 10, 0 };

        var rows = TeamStandingsHelper.Compute(teams, standings, races, map);

        Assert.Equal(new[] { "Team A", "Team C", "Team B" }, rows.Select(r => r.TeamName));
    }

    [Fact]
    public void ResolveCarForTeam_returnsStoredCarOrNull()
    {
        var race = new RaceResult();
        race.TeamCars.Add(new RaceTeamCar { TeamId = 1, Car = "Mercedes" });
        race.TeamCars.Add(new RaceTeamCar { TeamId = 2, Car = "" });

        Assert.Equal("Mercedes", TeamStandingsHelper.ResolveCarForTeam(race, 1));
        Assert.Null(TeamStandingsHelper.ResolveCarForTeam(race, 2));
        Assert.Null(TeamStandingsHelper.ResolveCarForTeam(race, 3));
        Assert.Null(TeamStandingsHelper.ResolveCarForTeam(race, null));
    }
}
