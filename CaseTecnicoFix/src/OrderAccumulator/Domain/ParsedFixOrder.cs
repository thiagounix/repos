namespace OrderAccumulator.Domain;

public sealed record ParsedFixOrder(
    string? ClOrdId,
    string? Symbol,
    char? Side,
    decimal? Quantity,
    decimal? Price,
    bool ClOrdIdFormatInvalid = false,
    bool SymbolFormatInvalid = false,
    bool SideFormatInvalid = false,
    bool QuantityFormatInvalid = false,
    bool PriceFormatInvalid = false);
