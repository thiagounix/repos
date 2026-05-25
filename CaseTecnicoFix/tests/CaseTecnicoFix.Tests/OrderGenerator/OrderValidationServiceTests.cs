using OrderGenerator.Domain;

namespace CaseTecnicoFix.Tests.OrderGenerator;

public sealed class OrderValidationServiceTests
{
    private readonly OrderValidationService _service = new();

    [Fact]
    public void Validate_WhenInputIsValid_ReturnsNormalizedOrder()
    {
        var form = new OrderFormInputModel
        {
            Symbol = "petr4",
            Side = "compra",
            Quantity = 150,
            Price = "10,50"
        };

        var result = _service.Validate(form);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Order);
        Assert.Equal("PETR4", result.Order!.Symbol);
        Assert.Equal("Compra", result.Order.Side);
        Assert.Equal(150, result.Order.Quantity);
        Assert.Equal(10.50m, result.Order.Price);
    }

    [Fact]
    public void Validate_WhenSymbolIsInvalid_ReturnsSymbolError()
    {
        var form = new OrderFormInputModel
        {
            Symbol = "ABCD1",
            Side = "Compra",
            Quantity = 100,
            Price = "10.00"
        };

        var result = _service.Validate(form);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(form.Symbol));
    }

    [Fact]
    public void Validate_WhenSideIsInvalid_ReturnsSideError()
    {
        var form = new OrderFormInputModel
        {
            Symbol = "PETR4",
            Side = "LadoX",
            Quantity = 100,
            Price = "10.00"
        };

        var result = _service.Validate(form);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(form.Side));
    }

    [Fact]
    public void Validate_WhenQuantityIsOutOfRange_ReturnsQuantityError()
    {
        var form = new OrderFormInputModel
        {
            Symbol = "VALE3",
            Side = "Venda",
            Quantity = 100000,
            Price = "20.00"
        };

        var result = _service.Validate(form);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(form.Quantity));
    }

    [Fact]
    public void Validate_WhenQuantityIsMissing_ReturnsQuantityError()
    {
        var form = new OrderFormInputModel
        {
            Symbol = "PETR4",
            Side = "Compra",
            Quantity = null,
            Price = "10.00"
        };

        var result = _service.Validate(form);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(form.Quantity));
    }

    [Fact]
    public void Validate_WhenPriceIsNotMultipleOfOneCent_ReturnsPriceError()
    {
        var form = new OrderFormInputModel
        {
            Symbol = "VIIA4",
            Side = "Compra",
            Quantity = 200,
            Price = "10,005"
        };

        var result = _service.Validate(form);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(form.Price) && e.Message.Contains("0.01"));
    }

    [Fact]
    public void Validate_WhenPriceIsOutOfRange_ReturnsPriceError()
    {
        var form = new OrderFormInputModel
        {
            Symbol = "VALE3",
            Side = "Venda",
            Quantity = 100,
            Price = "1000.00"
        };

        var result = _service.Validate(form);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(form.Price) && e.Message.Contains("menor que 1000"));
    }
}
