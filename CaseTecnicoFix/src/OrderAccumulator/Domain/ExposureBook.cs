using System.Collections.Concurrent;

namespace OrderAccumulator.Domain;

public sealed class ExposureBook
{
    private readonly decimal _limitPerSymbol;
    private readonly ConcurrentDictionary<string, decimal> _exposureBySymbol = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public ExposureBook(decimal limitPerSymbol)
    {
        _limitPerSymbol = limitPerSymbol;
    }

    public ExposureDecision EvaluateAndApply(OrderInput order)
    {
        var notional = order.Price * order.Quantity;

        // Regra do case: exposicao = compras - vendas.
        var delta = order.Side == OrderSide.Compra ? notional : -notional;

        lock (_sync)
        {
            var currentExposure = _exposureBySymbol.GetValueOrDefault(order.Symbol, 0m);
            var projectedExposure = currentExposure + delta;

            if (Math.Abs(projectedExposure) > _limitPerSymbol)
            {
                var reason = $"Limite de exposicao excedido para {order.Symbol}. Atual={currentExposure:F2}, Projetada={projectedExposure:F2}";
                return ExposureDecision.CreateRejected(reason, currentExposure);
            }

            _exposureBySymbol[order.Symbol] = projectedExposure;
            var message = $"Ordem aceita. Exposicao atual de {order.Symbol} = {projectedExposure:F2}";
            return ExposureDecision.CreateAccepted(message, projectedExposure);
        }
    }

    public decimal GetExposure(string symbol)
    {
        return _exposureBySymbol.GetValueOrDefault(symbol, 0m);
    }
}

public sealed class ExposureDecision
{
    private ExposureDecision(bool accepted, string message, decimal exposureAfter)
    {
        Accepted = accepted;
        Message = message;
        ExposureAfter = exposureAfter;
    }

    public bool Accepted { get; }

    public string Message { get; }

    public decimal ExposureAfter { get; }

    public static ExposureDecision CreateAccepted(string message, decimal exposureAfter)
    {
        return new ExposureDecision(true, message, exposureAfter);
    }

    public static ExposureDecision CreateRejected(string message, decimal exposureAfter)
    {
        return new ExposureDecision(false, message, exposureAfter);
    }
}
