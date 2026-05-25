namespace OrderAccumulator.Domain;

public sealed class OrderValidationService
{
    private static readonly HashSet<string> AllowedSymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        "PETR4",
        "VALE3",
        "VIIA4"
    };

    public OrderValidationResult Validate(ParsedFixOrder parsedOrder)
    {
        if (parsedOrder.ClOrdIdFormatInvalid)
        {
            return OrderValidationResult.Invalid("Tag 11 (ClOrdID) invalido.");
        }

        if (parsedOrder.SymbolFormatInvalid)
        {
            return OrderValidationResult.Invalid("Tag 55 (Symbol) invalido.");
        }

        if (parsedOrder.SideFormatInvalid)
        {
            return OrderValidationResult.Invalid("Tag 54 (Side) invalido.");
        }

        if (parsedOrder.QuantityFormatInvalid)
        {
            return OrderValidationResult.Invalid("Tag 38 (OrderQty) invalido.");
        }

        if (parsedOrder.PriceFormatInvalid)
        {
            return OrderValidationResult.Invalid("Tag 44 (Price) invalido.");
        }

        if (string.IsNullOrWhiteSpace(parsedOrder.ClOrdId))
        {
            return OrderValidationResult.Invalid("Tag 11 (ClOrdID) obrigatorio.");
        }

        if (string.IsNullOrWhiteSpace(parsedOrder.Symbol))
        {
            return OrderValidationResult.Invalid("Tag 55 (Symbol) obrigatorio.");
        }

        var symbol = parsedOrder.Symbol.Trim().ToUpperInvariant();
        if (!AllowedSymbols.Contains(symbol))
        {
            return OrderValidationResult.Invalid("Symbol invalido. Permitidos: PETR4, VALE3, VIIA4.");
        }

        if (!parsedOrder.Side.HasValue)
        {
            return OrderValidationResult.Invalid("Tag 54 (Side) obrigatorio.");
        }

        var side = parsedOrder.Side.Value switch
        {
            '1' => OrderSide.Compra,
            '2' => OrderSide.Venda,
            _ => (OrderSide?)null
        };

        if (!side.HasValue)
        {
            return OrderValidationResult.Invalid("Side invalido. Use 1 (Compra) ou 2 (Venda).");
        }

        if (!parsedOrder.Quantity.HasValue)
        {
            return OrderValidationResult.Invalid("Tag 38 (OrderQty) obrigatorio.");
        }

        var quantityDecimal = parsedOrder.Quantity.Value;
        if (quantityDecimal <= 0m || quantityDecimal >= 100000m || quantityDecimal != decimal.Truncate(quantityDecimal))
        {
            return OrderValidationResult.Invalid("Quantidade invalida. Deve ser inteiro positivo menor que 100000.");
        }

        if (!parsedOrder.Price.HasValue)
        {
            return OrderValidationResult.Invalid("Tag 44 (Price) obrigatorio.");
        }

        var price = parsedOrder.Price.Value;
        if (price <= 0m || price >= 1000m)
        {
            return OrderValidationResult.Invalid("Preco invalido. Deve ser positivo e menor que 1000.");
        }

        var cents = price * 100m;
        if (cents != decimal.Truncate(cents))
        {
            return OrderValidationResult.Invalid("Preco invalido. Deve ser multiplo de 0.01.");
        }

        var order = new OrderInput(
            parsedOrder.ClOrdId.Trim(),
            symbol,
            side.Value,
            (int)quantityDecimal,
            price);

        return OrderValidationResult.Valid(order);
    }
}

public sealed class OrderValidationResult
{
    private OrderValidationResult(bool isValid, OrderInput? order, string? errorMessage)
    {
        IsValid = isValid;
        Order = order;
        ErrorMessage = errorMessage;
    }

    public bool IsValid { get; }

    public OrderInput? Order { get; }

    public string? ErrorMessage { get; }

    public static OrderValidationResult Invalid(string message)
    {
        return new OrderValidationResult(false, null, message);
    }

    public static OrderValidationResult Valid(OrderInput order)
    {
        return new OrderValidationResult(true, order, null);
    }
}
