using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Vulbis.Launcher;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// How many beans each king or queen gives during the Galette des Was
    /// (content/fights/royal_beans.json).
    /// </summary>
    /// <remarks>
    /// The client's table has one row at 100 % a boss, with its criterion, and no quantity. The
    /// figures are those of the 2026 edition in Dofus pour les noobs, which also says that several
    /// kings in one fight do not add up.
    /// </remarks>
    public static class RoyalBeans
    {
        /// <summary>The bean's template.</summary>
        public const int Bean = 22318;

        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "fights/royal_beans.json";

        private static readonly Lazy<Dictionary<int, int>> Quantities = new(Read);

        /// <summary>The beans that monster gives; one for a king the file does not name.</summary>
        public static int QuantityOf(int monster) => Quantities.Value.GetValueOrDefault(monster, 1);

        private static Dictionary<int, int> Read()
        {
            string path = Paths.ContentFile(AuthoredFile);
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                return doc.RootElement.GetProperty("beans").EnumerateObject()
                    .ToDictionary(row => int.Parse(row.Name), row => row.Value.GetInt32());
            }
            catch (Exception ex) when (ex is IOException or JsonException or FormatException or KeyNotFoundException)
            {
                Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
                return new Dictionary<int, int>();
            }
        }
    }
}
