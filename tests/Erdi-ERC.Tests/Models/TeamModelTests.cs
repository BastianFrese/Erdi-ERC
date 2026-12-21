using Erdi_ERC.Models;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Erdi_ERC.Tests.Models;

public class TeamModelTests
{
    [Fact]
    public void Team_StandingUndRaceTeamCar_PersistierenUndUniqueConstraintGreift()
    {
        using var ctx = new SqliteTestContext();

        ctx.Db.Leagues.Add(new League { Id = "L1", Name = "Liga 1" });
        var team = new Team { LeagueId = "L1", Name = "Boxenluder" };
        ctx.Db.Teams.Add(team);
        ctx.Db.SaveChanges();

        ctx.Db.DriverStandings.Add(new DriverStanding
        {
            LeagueId = "L1",
            Driver = "Fahrer A",
            Team = team.Name,
            TeamId = team.Id
        });

        var race = new RaceResult
        {
            LeagueId = "L1",
            Date = new DateTime(2026, 9, 20),
            Track = "Imola",
            Winner = "Fahrer A",
            FastestLap = "Fahrer A"
        };
        ctx.Db.RaceResults.Add(race);
        ctx.Db.SaveChanges();

        ctx.Db.RaceTeamCars.Add(new RaceTeamCar
        {
            RaceResultId = race.RowId,
            TeamId = team.Id,
            Car = "Mercedes"
        });
        ctx.Db.SaveChanges();

        using (var read = ctx.NewContext())
        {
            var league = read.Leagues
                .Include(l => l.Teams)
                .Single(l => l.Id == "L1");
            var loadedTeam = Assert.Single(league.Teams);
            Assert.Equal("Boxenluder", loadedTeam.Name);
            Assert.Equal(team.Id, loadedTeam.Id);

            var standing = read.DriverStandings.Single(s => s.Driver == "Fahrer A");
            Assert.Equal(team.Id, standing.TeamId);

            var loadedRace = read.RaceResults.Include(r => r.TeamCars).Single(r => r.RowId == race.RowId);
            var car = Assert.Single(loadedRace.TeamCars);
            Assert.Equal(team.Id, car.TeamId);
            Assert.Equal("Mercedes", car.Car);
        }

        using (var dup = ctx.NewContext())
        {
            dup.RaceTeamCars.Add(new RaceTeamCar
            {
                RaceResultId = race.RowId,
                TeamId = team.Id,
                Car = "Alpine"
            });
            Assert.Throws<DbUpdateException>(() => dup.SaveChanges());
        }
    }
}
