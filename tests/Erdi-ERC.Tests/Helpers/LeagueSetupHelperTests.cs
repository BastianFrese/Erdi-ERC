using Erdi_ERC.Helpers;

namespace Erdi_ERC.Tests.Helpers;

public class LeagueSetupHelperTests
{
    private static readonly Func<string, string> UrlFor = key => key switch
    {
        "teams" => "/AdminLeague/Teams?leagueId=l1",
        "rennen" => "/AdminLeague/EnterRace?leagueId=l1",
        _ => "/" + key,
    };

    [Fact]
    public void Build_AllesLeer_VierOffeneSchritteInFesterReihenfolge()
    {
        var steps = LeagueSetupHelper.Build(false, 0, 0, 0, 0, false, UrlFor);

        Assert.Equal(new[] { "basis", "fahrer", "teams", "rennen" }, steps.Select(s => s.Key));
        Assert.All(steps, s => Assert.False(s.IsDone));
        Assert.Equal(
            new[] { "Name und Saison", "Fahrer eintragen", "Teams bilden", "Rennen eintragen" },
            steps.Select(s => s.Title));
        Assert.Equal(
            new[] { "Namen und Saison eintragen", "Fahrer eintragen", "Teams bilden", "Rennen eintragen" },
            steps.Select(s => s.ActionLabel));
        Assert.Equal(
            new[] { "#liga-details", "#standings", "/AdminLeague/Teams?leagueId=l1", "/AdminLeague/EnterRace?leagueId=l1" },
            steps.Select(s => s.ActionUrl));
        Assert.Equal("Trage ein, welche Saison gerade läuft (z. B. 2027).", steps[0].Description);
        Assert.Equal("Trage zuerst die Fahrer ein, die mitspielen.", steps[1].Description);
        Assert.Equal("Lege Teams mit je zwei Fahrern an.", steps[2].Description);
        Assert.Equal("Trage das erste Rennergebnis ein.", steps[3].Description);
    }

    [Fact]
    public void Build_FuenfFahrerOhneTeams_FahrerFertigTeamsOffen()
    {
        var steps = LeagueSetupHelper.Build(false, 5, 0, 5, 0, false, UrlFor);

        Assert.True(steps.Single(s => s.Key == "fahrer").IsDone);
        Assert.Equal("5 Fahrer sind eingetragen.", steps.Single(s => s.Key == "fahrer").Description);

        var teams = steps.Single(s => s.Key == "teams");
        Assert.False(teams.IsDone);
        Assert.Equal("5 Fahrer haben noch kein Team.", teams.Description);
    }

    [Fact]
    public void Build_VierFahrerZweiTeams_TeamsFertig()
    {
        var steps = LeagueSetupHelper.Build(false, 4, 2, 0, 0, false, UrlFor);

        var teams = steps.Single(s => s.Key == "teams");
        Assert.True(teams.IsDone);
        Assert.Equal("2 Teams sind fertig — jeder Fahrer hat ein Team.", teams.Description);
    }

    [Fact]
    public void Build_DreiRennen_RennenFertig()
    {
        var steps = LeagueSetupHelper.Build(false, 0, 0, 0, 3, false, UrlFor);

        var rennen = steps.Single(s => s.Key == "rennen");
        Assert.True(rennen.IsDone);
        Assert.Equal("3 Rennen sind eingetragen.", rennen.Description);
    }

    [Fact]
    public void Build_MitAktuellerSaison_BasisFertig()
    {
        var steps = LeagueSetupHelper.Build(false, 0, 0, 0, 0, true, UrlFor);

        var basis = steps.Single(s => s.Key == "basis");
        Assert.True(basis.IsDone);
        Assert.Equal("Name und Saison sind gesetzt.", basis.Description);
    }
}
