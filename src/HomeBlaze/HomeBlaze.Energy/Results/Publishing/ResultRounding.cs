namespace HomeBlaze.Energy.Results.Publishing;

/// <summary>
/// Rounds results that become state, because history records every change, however small.
/// </summary>
internal static class ResultRounding
{
    /// <summary>To a hundredth of a cent.</summary>
    public static decimal RoundMoney(decimal value) => decimal.Round(value, 4);

    /// <summary>To a whole W or Wh.</summary>
    public static decimal RoundEnergy(decimal value) => decimal.Round(value);

    /// <summary>To a hundredth of a percent.</summary>
    public static decimal? RoundShare(decimal? value) => value is { } share ? decimal.Round(share, 4) : null;
}
