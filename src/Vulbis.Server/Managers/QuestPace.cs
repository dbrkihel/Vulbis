using System;

namespace Vulbis.Server.Managers;

/// <summary>
/// How long the quests that take days make a character wait, as the server's settings have it. At
/// their defaults it is the official servers' pace.
/// </summary>
internal static class QuestPace
{
    /// <summary>
    /// The calendar pages one offering gives to a character carrying <paramref name="held"/> of the
    /// <paramref name="pages"/> «El año del dragón» asks for, so that
    /// <see cref="ServerSettings.AlmanaxYearOfferings"/> offerings are enough. Never more than are missing.
    /// </summary>
    internal static int CalendarPages(int pages, int held)
    {
        int offerings = Math.Clamp(ServerSettings.Current.AlmanaxYearOfferings, 1, Math.Max(1, pages));
        int each = (pages + offerings - 1) / offerings;
        // Whoever has them all still gets the day's page, as ever.
        return Math.Clamp(pages - held, 1, each);
    }

    /// <summary>How long a wanted criminal or monster stays away once taken.</summary>
    internal static TimeSpan WantedAbsence => TimeSpan.FromMinutes(Math.Max(1, ServerSettings.Current.WantedAbsenceMinutes));

    /// <summary>Up to how much sooner or later it comes back: a quarter of an hour, or less when it is away for little.</summary>
    internal static TimeSpan WantedSpread => TimeSpan.FromMinutes(Math.Min(15, (int)WantedAbsence.TotalMinutes / 4));
}
