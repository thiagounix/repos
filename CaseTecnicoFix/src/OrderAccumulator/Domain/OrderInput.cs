namespace OrderAccumulator.Domain;

public enum OrderSide
{
    Compra = 1,
    Venda = 2
}

public sealed record OrderInput(
    string ClOrdId,
    string Symbol,
    OrderSide Side,
    int Quantity,
    decimal Price);
