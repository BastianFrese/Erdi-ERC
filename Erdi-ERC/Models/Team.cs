namespace Erdi_ERC.Models
{
    /// <summary>Fixes Zweier-Team innerhalb einer Liga (Teamwertung).</summary>
    public class Team
    {
        public int Id { get; set; }
        public string LeagueId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>Auto, das ein Team in einem einzelnen Rennen fährt (leer = nicht erfasst).</summary>
    public class RaceTeamCar
    {
        public int Id { get; set; }
        public int RaceResultId { get; set; }
        public int TeamId { get; set; }
        public string Car { get; set; } = string.Empty;
    }
}
