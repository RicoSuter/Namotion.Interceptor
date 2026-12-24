namespace HomeBlaze.Energy.Tariffs;

/// <summary>
/// A price for the local times from <paramref name="From"/> (inclusive) to <paramref name="To"/> (exclusive) on the given day types.
/// </summary>
/// <param name="Days">At least one day type.</param>
/// <param name="From">Start of the window.</param>
/// <param name="To">End of the window. 00:00 means the end of the day. A value before <paramref name="From"/> covers the evening and the early morning of the same calendar day. Equal to <paramref name="From"/> is only allowed as 00:00 to 00:00, the whole day.</param>
/// <param name="ImportPrice">Price per kWh imported.</param>
/// <param name="ExportPrice">Price per kWh exported, or null for the default export price of its period or tariff.</param>
internal sealed record TariffWindow(TariffDays Days, TimeOnly From, TimeOnly To, decimal ImportPrice, decimal? ExportPrice);
