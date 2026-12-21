using Erdi_ERC.Helpers;
using Erdi_ERC.Models;
using Xunit;

namespace Erdi_ERC.Tests.Helpers;

/// <summary>
/// Tests für die TeamId-Auflösung (<see cref="RaceTeamLookup.TeamIdOf"/> und
/// <see cref="RaceTeamHelper.ResolveTeamIdForRaceDriver"/>): gleiche Entscheidungsreihenfolge
/// wie die Text-Auflösung (Reserve-Override → Gast-Hauptfahrer → eigene Zeile → ReserveForDriver).
/// </summary>
public class RaceTeamHelperTeamIdTests
{
    private static DriverStanding Standing(string driver, int? teamId = null, bool isReserve = false, string? reserveFor = null) => new()
    {
        Driver = driver,
        TeamId = teamId,
        IsReserveDriver = isReserve,
        ReserveForDriver = reserveFor ?? string.Empty
    };

    private static RaceResult BuildRace() => new()
    {
        LeagueId = "l1",
        Date = DateTime.UtcNow,
        Track = "Test"
    };

    [Fact]
    public void TeamIdOf_returnsStandingTeamId_orNull()
    {
        var lookup = new RaceTeamLookup(new[] { Standing("A1", 10), Standing("Ohne") });

        Assert.Equal(10, lookup.TeamIdOf("A1"));
        Assert.Equal(10, lookup.TeamIdOf("  a1  "));
        Assert.Null(lookup.TeamIdOf("Ohne"));
        Assert.Null(lookup.TeamIdOf("Unbekannt"));
        Assert.Null(lookup.TeamIdOf(null));
    }

    [Fact]
    public void ResolveTeamIdForRaceDriver_ownDriver_returnsOwnTeamId()
    {
        var race = BuildRace();
        var lookup = new RaceTeamLookup(new[] { Standing("A1", 10) });

        Assert.Equal(10, RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, "A1"));
    }

    [Fact]
    public void ResolveTeamIdForRaceDriver_reserveWithRaceOverride_returnsMainTeamId()
    {
        var race = BuildRace();
        race.ReserveAssignments.Add(new RaceReserveAssignment { ReserveDriver = "R1", MainDriver = "A1" });
        var lookup = new RaceTeamLookup(new[] { Standing("A1", 10), Standing("R1", isReserve: true) });

        Assert.Equal(10, RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, "R1"));
    }

    [Fact]
    public void ResolveTeamIdForRaceDriver_reserveWithStandardReserveFor_returnsMainTeamId()
    {
        var race = BuildRace();
        var lookup = new RaceTeamLookup(new[]
        {
            Standing("A1", 10),
            Standing("R1", isReserve: true, reserveFor: "A1")
        });

        Assert.Equal(10, RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, "R1"));
    }

    [Fact]
    public void ResolveTeamIdForRaceDriver_guestWithMainAssignment_returnsMainTeamId()
    {
        var race = BuildRace();
        race.GuestAssignments.Add(new RaceGuestAssignment { GuestDriver = "G1", MainDriver = "A1" });
        var lookup = new RaceTeamLookup(new[] { Standing("A1", 10) });

        Assert.Equal(10, RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, "G1"));
    }

    [Fact]
    public void ResolveTeamIdForRaceDriver_driverWithoutTeam_returnsNull()
    {
        var race = BuildRace();
        var lookup = new RaceTeamLookup(new[] { Standing("A1") });

        Assert.Null(RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, "A1"));
        Assert.Null(RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, "Unbekannt"));
        Assert.Null(RaceTeamHelper.ResolveTeamIdForRaceDriver(lookup, race, ""));
    }
}
