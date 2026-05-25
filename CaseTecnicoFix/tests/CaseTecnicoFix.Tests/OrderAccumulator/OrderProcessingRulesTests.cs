using OrderAccumulator.Domain;

namespace CaseTecnicoFix.Tests.OrderAccumulator;

public sealed class OrderProcessingRulesTests
{
    private readonly OrderValidationService _validationService = new();

    [Fact]
    public void Validate_WhenFixOrderIsValid_ReturnsOrder()
    {
        var parsedOrder = new ParsedFixOrder(
            ClOrdId: "ORD-1",
            Symbol: "PETR4",
            Side: '1',
            Quantity: 100m,
            Price: 15.20m);

        var result = _validationService.Validate(parsedOrder);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Order);
        Assert.Equal(OrderSide.Compra, result.Order!.Side);
    }

    [Fact]
    public void Validate_WhenSideIsInvalid_ReturnsError()
    {
        var parsedOrder = new ParsedFixOrder(
            ClOrdId: "ORD-2",
            Symbol: "VALE3",
            Side: '3',
            Quantity: 100m,
            Price: 30.00m);

        var result = _validationService.Validate(parsedOrder);

        Assert.False(result.IsValid);
        Assert.Contains("Side invalido", result.ErrorMessage);
    }

    [Fact]
    public void Validate_WhenSymbolIsInvalid_ReturnsError()
    {
        var parsedOrder = new ParsedFixOrder(
            ClOrdId: "ORD-2B",
            Symbol: "ABCD1",
            Side: '1',
            Quantity: 100m,
            Price: 30.00m);

        var result = _validationService.Validate(parsedOrder);

        Assert.False(result.IsValid);
        Assert.Contains("Symbol invalido", result.ErrorMessage);
    }

    [Fact]
    public void Validate_WhenQuantityHasInvalidFormat_ReturnsError()
    {
        var parsedOrder = new ParsedFixOrder(
            ClOrdId: "ORD-2A",
            Symbol: "VALE3",
            Side: '1',
            Quantity: null,
            Price: 30.00m,
            QuantityFormatInvalid: true);

        var result = _validationService.Validate(parsedOrder);

        Assert.False(result.IsValid);
        Assert.Contains("Tag 38 (OrderQty) invalido.", result.ErrorMessage);
    }

    [Fact]
    public void Validate_WhenQuantityIsFraction_ReturnsError()
    {
        var parsedOrder = new ParsedFixOrder(
            ClOrdId: "ORD-2C",
            Symbol: "VALE3",
            Side: '1',
            Quantity: 10.5m,
            Price: 30.00m);

        var result = _validationService.Validate(parsedOrder);

        Assert.False(result.IsValid);
        Assert.Contains("Quantidade invalida", result.ErrorMessage);
    }

    [Fact]
    public void Validate_WhenPriceIsOutOfRange_ReturnsError()
    {
        var parsedOrder = new ParsedFixOrder(
            ClOrdId: "ORD-2D",
            Symbol: "VALE3",
            Side: '2',
            Quantity: 10m,
            Price: 1000m);

        var result = _validationService.Validate(parsedOrder);

        Assert.False(result.IsValid);
        Assert.Contains("Preco invalido", result.ErrorMessage);
    }

    [Fact]
    public void EvaluateAndApply_WhenOrderFitsLimit_UpdatesExposure()
    {
        var book = new ExposureBook(1000m);
        var order = new OrderInput("ORD-3", "PETR4", OrderSide.Compra, 100, 9m);

        var decision = book.EvaluateAndApply(order);

        Assert.True(decision.Accepted);
        Assert.Equal(900m, book.GetExposure("PETR4"));
    }

    [Fact]
    public void EvaluateAndApply_WhenOrderExceedsLimit_DoesNotChangeExposure()
    {
        var book = new ExposureBook(1000m);
        var firstOrder = new OrderInput("ORD-4", "PETR4", OrderSide.Compra, 100, 9m);
        var secondOrder = new OrderInput("ORD-5", "PETR4", OrderSide.Compra, 20, 10m);

        _ = book.EvaluateAndApply(firstOrder);
        var decision = book.EvaluateAndApply(secondOrder);

        Assert.False(decision.Accepted);
        Assert.Equal(900m, book.GetExposure("PETR4"));
    }

    [Fact]
    public void EvaluateAndApply_WhenProjectedExposureEqualsLimit_Accepts()
    {
        var book = new ExposureBook(1000m);
        var order = new OrderInput("ORD-5A", "PETR4", OrderSide.Compra, 100, 10m);

        var decision = book.EvaluateAndApply(order);

        Assert.True(decision.Accepted);
        Assert.Equal(1000m, book.GetExposure("PETR4"));
    }

    [Fact]
    public void EvaluateAndApply_WhenProjectedExposureBelowNegativeLimit_Rejects()
    {
        var book = new ExposureBook(1000m);
        var sellOrder = new OrderInput("ORD-5B", "PETR4", OrderSide.Venda, 101, 10m);

        var decision = book.EvaluateAndApply(sellOrder);

        Assert.False(decision.Accepted);
        Assert.Equal(0m, book.GetExposure("PETR4"));
    }

    [Fact]
    public void EvaluateAndApply_WhenSellOrderArrives_ReducesExposure()
    {
        var book = new ExposureBook(1000m);
        var buyOrder = new OrderInput("ORD-6", "VIIA4", OrderSide.Compra, 100, 9m);
        var sellOrder = new OrderInput("ORD-7", "VIIA4", OrderSide.Venda, 20, 10m);

        _ = book.EvaluateAndApply(buyOrder);
        var decision = book.EvaluateAndApply(sellOrder);

        Assert.True(decision.Accepted);
        Assert.Equal(700m, book.GetExposure("VIIA4"));
    }
}
