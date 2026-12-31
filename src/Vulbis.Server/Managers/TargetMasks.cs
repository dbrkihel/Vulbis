using System.Collections.Concurrent;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// A row's target mask ("a,A,*e968") taken apart once. The masks are a few thousand and never
    /// change; every plan of a fighter reads them tens of thousands of times.
    /// </summary>
    internal static class TargetMasks
    {
        private static readonly ConcurrentDictionary<string, string[]> Taken = new();

        /// <summary>Its letters, trimmed and in order. Shared by everybody: not to be written to.</summary>
        internal static string[] Of(string? mask)
            => Taken.GetOrAdd(mask ?? "", static text => text.Split(',', System.StringSplitOptions.TrimEntries));
    }
}
