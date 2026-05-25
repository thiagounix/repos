using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using OrderGenerator.Domain;
using OrderGenerator.Fix;

namespace OrderGenerator.Pages;

public class IndexModel : PageModel
{
    private readonly ILogger<IndexModel> _logger;
    private readonly IFixOrderSender _fixOrderSender;
    private readonly OrderValidationService _orderValidationService;

    public IndexModel(
        ILogger<IndexModel> logger,
        IFixOrderSender fixOrderSender,
        OrderValidationService orderValidationService)
    {
        _logger = logger;
        _fixOrderSender = fixOrderSender;
        _orderValidationService = orderValidationService;
    }

    public IReadOnlyList<string> SymbolOptions => _orderValidationService.SymbolOptions;

    public IReadOnlyList<string> SideOptions => _orderValidationService.SideOptions;

    [BindProperty]
    public OrderFormInputModel Order { get; set; } = new();

    public string? SuccessMessage { get; private set; }

    public async Task OnPostAsync()
    {
        var validation = _orderValidationService.Validate(Order);
        if (!validation.IsValid || validation.Order is null)
        {
            foreach (var error in validation.Errors)
            {
                ModelState.AddModelError($"Order.{error.Field}", error.Message);
            }

            _logger.LogInformation("Ordem invalida recebida no OrderGenerator.");
            return;
        }

        var sendResult = await _fixOrderSender.SendNewOrderAsync(validation.Order);
        if (!sendResult.RequestSent)
        {
            ModelState.AddModelError(string.Empty, sendResult.Message);
            return;
        }

        if (!sendResult.HasExecutionReport)
        {
            ModelState.AddModelError(string.Empty, $"ClOrdID={sendResult.ClOrdId} | {sendResult.Message}");
            return;
        }

        if (string.Equals(sendResult.ExecType, "Rejected", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError(string.Empty, $"ClOrdID={sendResult.ClOrdId} | {sendResult.Message}");
            return;
        }

        SuccessMessage = $"ClOrdID={sendResult.ClOrdId} | {sendResult.Message}";
    }
}
