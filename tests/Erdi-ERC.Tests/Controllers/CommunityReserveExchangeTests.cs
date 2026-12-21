using Erdi_ERC.Controllers;
using Erdi_ERC.Models;
using Erdi_ERC.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Erdi_ERC.Tests.Controllers;

/// <summary>
/// Die öffentliche Ersatzfahrer-Börse zeigt nur aktive Ligen: Ersatzfahrer aus
/// archivierten Ligen tauchen weder in den Einträgen noch in der Liga-Auswahl auf.
/// </summary>
public class CommunityReserveExchangeTests
{
    [Fact]
    public async Task ReserveExchange_zeigtKeineErsatzfahrer_archivierterLigen()
    {
        using var ctx = new SqliteTestContext();
        ctx.Db.Leagues.AddRange(
            new League { Id = "aktiv", Name = "Aktiv Liga" },
            new League { Id = "alt", Name = "Alt Liga", IsArchived = true });
        ctx.Db.DriverStandings.AddRange(
            new DriverStanding { LeagueId = "aktiv", Driver = "Aktiv Reserve", IsReserveDriver = true, ReserveForDriver = "Aktiv Main", Position = 2, Points = 10 },
            new DriverStanding { LeagueId = "alt", Driver = "Alt Reserve", IsReserveDriver = true, ReserveForDriver = "Alt Main", Position = 2, Points = 10 });
        ctx.Db.SaveChanges();

        var controller = new CommunityController(ctx.Db);

        var result = await controller.ReserveExchange();

        var view = Assert.IsType<ViewResult>(result);
        var vm = Assert.IsType<ReserveExchangePageViewModel>(view.Model);
        Assert.Equal("Aktiv Reserve", Assert.Single(vm.Entries).Driver);
        Assert.Equal(new[] { "aktiv" }, vm.LeagueIds.ToArray());
    }
}
