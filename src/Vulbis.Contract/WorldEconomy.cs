namespace Vulbis.ServerMods;

/// <summary>What a market has to know of the world it is in: what its calendar asks for and what money there is.</summary>
public interface IWorldEconomy
{
    /// <summary>The offerings of the Almanax days that begin between two moments, in their order.</summary>
    IReadOnlyList<AlmanaxOffering> Offerings(DateTimeOffset from, DateTimeOffset to);

    /// <summary>What every character owns in kamas. An account's bank counts for its highest character.</summary>
    IReadOnlyList<CharacterWealth> Wealth();
}

/// <summary>What a day's saint is offered, from the moment that day begins.</summary>
public readonly record struct AlmanaxOffering(DateTimeOffset Begins, int ItemId, int Quantity);

public readonly record struct CharacterWealth(long AccountId, int Level, long Kamas);
