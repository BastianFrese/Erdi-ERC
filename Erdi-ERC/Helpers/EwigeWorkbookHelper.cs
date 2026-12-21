namespace Erdi_ERC.Helpers
{
    /// <summary>
    /// Zentraler Pfad zur aktiven Ewige-Liste-Arbeitsmappe — genutzt von Stats (Anzeige),
    /// Admin (Upload) und AdminLeagueManagement (Archiv-Snapshot).
    /// </summary>
    public static class EwigeWorkbookHelper
    {
        public static string GetPath(IWebHostEnvironment env)
        {
            return Path.Combine(env.ContentRootPath, "data", "ewige", "active.xlsx");
        }

        /// <summary>
        /// Excel-Sheet-Name: ungültige Zeichen entfernen, trimmen, leer → "Liga", max. 31 Zeichen.
        /// Wird von Live-Anzeige, Archiv-Snapshot und Snapshot-Aufräumen identisch genutzt.
        /// </summary>
        public static string BuildSheetName(string value)
        {
            var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '[', ']', '*', '?', '/', '\\', ':' }).ToHashSet();
            var cleaned = new string((value ?? string.Empty).Where(c => !invalid.Contains(c)).ToArray()).Trim();
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                cleaned = "Liga";
            }

            return cleaned.Length <= 31 ? cleaned : cleaned[..31];
        }
    }
}
