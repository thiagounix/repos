using System.Globalization;

namespace OrderGenerator.Domain;

public sealed class OrderValidationService
{
    private static readonly HashSet<string> AllowedSymbols = new(StringComparer.OrdinalIgnoreCase)
    {
        "PETR4",
        "VALE3",
        "VIIA4"
    };

    private static readonly HashSet<string> AllowedSides = new(StringComparer.OrdinalIgnoreCase)
    {
        "Compra",
        "Venda"
    };

    public IReadOnlyList<string> SymbolOptions { get; } = new[] { "PETR4", "VALE3", "VIIA4" };

    public IReadOnlyList<string> SideOptions { get; } = new[] { "Compra", "Venda" };

    public OrderValidationResult Validate(OrderFormInputModel form)
    {
        var errors = new List<OrderValidationError>();
        var symbol = (form.Symbol ?? string.Empty).Trim().ToUpperInvariant();
        var side = NormalizeSide(form.Side);

        if (!AllowedSymbols.Contains(symbol))
        {
            errors.Add(new OrderValidationError(nameof(form.Symbol), "Simbolo invalido. Use PETR4, VALE3 ou VIIA4."));
        }

        if (!AllowedSides.Contains(side))
        {
            errors.Add(new OrderValidationError(nameof(form.Side), "Lado invalido. Use Compra ou Venda."));
        }

        if (!form.Quantity.HasValue || form.Quantity.Value <= 0 || form.Quantity.Value >= 100000)
        {
            errors.Add(new OrderValidationError(nameof(form.Quantity), "Quantidade deve ser inteiro positivo menor que 100000."));
        }

        if (!TryParsePrice(form.Price, out var price))
        {
            errors.Add(new OrderValidationError(nameof(form.Price), "Preco invalido. Informe um decimal valido."));
        }
        else
        {
            if (price <= 0m || price >= 1000m)
            {
                errors.Add(new OrderValidationError(nameof(form.Price), "Preco deve ser positivo e menor que 1000."));
            }

            var cents = price * 100m;
            if (cents != decimal.Truncate(cents))
            {
                errors.Add(new OrderValidationError(nameof(form.Price), "Preco deve ser multiplo de 0.01."));
            }
        }

        if (errors.Count > 0 || !form.Quantity.HasValue || !TryParsePrice(form.Price, out var parsedPrice))
        {
            return OrderValidationResult.Invalid(errors);
        }

        var order = new OrderInput(symbol, side, form.Quantity.Value, parsedPrice);
        return OrderValidationResult.Valid(order);
    }

    public static string NormalizeSide(string? side)
    {
        if (string.IsNullOrWhiteSpace(side))
        {
            return string.Empty;
        }

        var normalized = side.Trim();

        if (normalized.Equals("compra", StringComparison.OrdinalIgnoreCase))
        {
            return "Compra";
        }

        if (normalized.Equals("venda", StringComparison.OrdinalIgnoreCase))
        {
            return "Venda";
        }

        return normalized;
    }

    private static bool TryParsePrice(string? text, out decimal price)
    {
        price = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var raw = text.Trim();
        if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.GetCultureInfo("pt-BR"), out price))
        {
            return true;
        }

        return decimal.TryParse(raw.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out price);
    }
}

public sealed record OrderValidationError(string Field, string Message);

public sealed class OrderValidationResult
{
    private OrderValidationResult(bool isValid, OrderInput? order, IReadOnlyList<OrderValidationError> errors)
    {
        IsValid = isValid;
        Order = order;
        Errors = errors;
    }

    public bool IsValid { get; }

    public OrderInput? Order { get; }

    public IReadOnlyList<OrderValidationError> Errors { get; }

    public static OrderValidationResult Invalid(IReadOnlyList<OrderValidationError> errors)
    {
        return new OrderValidationResult(false, null, errors);
    }

    public static OrderValidationResult Valid(OrderInput order)
    {
        return new OrderValidationResult(true, order, Array.Empty<OrderValidationError>());
    }
}

public sealed class OrderFormInputModel
{
    public string Symbol { get; set; } = string.Empty;

    public string Side { get; set; } = string.Empty;

    public int? Quantity { get; set; }

    public string Price { get; set; } = string.Empty;
}
