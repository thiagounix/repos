using System.Text;
using Microsoft.Extensions.Options;
using OrderAccumulator.Domain;
using QuickFix;
using QuickFix.Fields.Converters;
using QuickFix.Fields;
using QuickFix.Logger;
using QuickFix.Store;

namespace OrderAccumulator.Fix;

public sealed class FixAcceptorOptions
{
    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 5001;

    public string SenderCompId { get; set; } = "ORDERACCUMULATOR";

    public string TargetCompId { get; set; } = "ORDERGENERATOR";

    public int HeartBtInt { get; set; } = 30;

    public string StorePath { get; set; } = "fix_store";

    public string LogPath { get; set; } = "fix_log";
}

public sealed class ExposureOptions
{
    public decimal LimitPerSymbol { get; set; } = 100_000_000m;
}

public sealed class FixOrderAccumulatorService : MessageCracker, IHostedService, IApplication
{
    private readonly ILogger<FixOrderAccumulatorService> _logger;
    private readonly IHostEnvironment _environment;
    private readonly FixAcceptorOptions _fixOptions;
    private readonly ExposureOptions _exposureOptions;
    private readonly OrderValidationService _orderValidationService;
    private readonly ExposureBook _exposureBook;

    private ThreadedSocketAcceptor? _acceptor;
    private int _fallbackOrderSequence;
    private int _executionSequence;
    private int _orderSequence;

    public FixOrderAccumulatorService(
        ILogger<FixOrderAccumulatorService> logger,
        IHostEnvironment environment,
        IOptions<FixAcceptorOptions> fixOptions,
        IOptions<ExposureOptions> exposureOptions,
        OrderValidationService orderValidationService,
        ExposureBook exposureBook)
    {
        _logger = logger;
        _environment = environment;
        _fixOptions = fixOptions.Value;
        _exposureOptions = exposureOptions.Value;
        _orderValidationService = orderValidationService;
        _exposureBook = exposureBook;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var settings = BuildSessionSettings();
            var storeFactory = new FileStoreFactory(settings);
            var logFactory = new FileLogFactory(settings);
            var messageFactory = new DefaultMessageFactory();

            _acceptor = new ThreadedSocketAcceptor(this, storeFactory, settings, logFactory, messageFactory);
            _acceptor.Start();

            _logger.LogInformation(
                "Acceptor FIX inicializado. SenderCompID={SenderCompId}, TargetCompID={TargetCompId}, Host={Host}, Port={Port}, Limit={Limit}",
                _fixOptions.SenderCompId,
                _fixOptions.TargetCompId,
                _fixOptions.Host,
                _fixOptions.Port,
                _exposureOptions.LimitPerSymbol);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao iniciar acceptor FIX do OrderAccumulator.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_acceptor is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            _acceptor.Stop();
            (_acceptor as IDisposable)?.Dispose();
            _logger.LogInformation("Acceptor FIX encerrado.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao encerrar acceptor FIX.");
        }

        return Task.CompletedTask;
    }

    public void FromApp(Message message, SessionID sessionID)
    {
        try
        {
            Crack(message, sessionID);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Falha ao tratar mensagem de aplicacao FIX.");
        }
    }

    public void OnMessage(QuickFix.FIX44.NewOrderSingle message, SessionID sessionID)
    {
        try
        {
            var parsed = ParseOrder(message);
            var validation = _orderValidationService.Validate(parsed);

            if (!validation.IsValid || validation.Order is null)
            {
                var fallbackOrder = BuildFallbackOrder(parsed);
                var reason = validation.ErrorMessage ?? "Ordem invalida.";
                SendExecutionReport(sessionID, fallbackOrder, false, reason, 0m);
                _logger.LogWarning("Ordem rejeitada na validacao: ClOrdID={ClOrdId}, Reason={Reason}", fallbackOrder.ClOrdId, reason);
                return;
            }

            var decision = _exposureBook.EvaluateAndApply(validation.Order);
            SendExecutionReport(sessionID, validation.Order, decision.Accepted, decision.Message, decision.ExposureAfter);

            _logger.LogInformation(
                "Ordem processada: ClOrdID={ClOrdId}, Symbol={Symbol}, Side={Side}, Qty={Qty}, Price={Price}, Accepted={Accepted}, Exposure={Exposure}",
                validation.Order.ClOrdId,
                validation.Order.Symbol,
                validation.Order.Side,
                validation.Order.Quantity,
                validation.Order.Price,
                decision.Accepted,
                decision.ExposureAfter);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha inesperada ao processar NewOrderSingle.");
            var fallbackOrder = BuildFallbackOrder(new ParsedFixOrder(null, null, null, null, null));
            SendExecutionReport(sessionID, fallbackOrder, false, "Falha interna ao processar ordem.", 0m);
        }
    }

    public void OnCreate(SessionID sessionID)
    {
        _logger.LogInformation("Sessao FIX criada: {SessionId}", sessionID);
    }

    public void OnLogon(SessionID sessionID)
    {
        _logger.LogInformation("Logon FIX realizado: {SessionId}", sessionID);
    }

    public void OnLogout(SessionID sessionID)
    {
        _logger.LogInformation("Logout FIX realizado: {SessionId}", sessionID);
    }

    public void ToAdmin(Message message, SessionID sessionID)
    {
    }

    public void FromAdmin(Message message, SessionID sessionID)
    {
    }

    public void ToApp(Message message, SessionID sessionID)
    {
    }

    private ParsedFixOrder ParseOrder(FieldMap message)
    {
        var clOrdIdResult = TryGetString(message, 11);
        var symbolResult = TryGetString(message, 55);
        var sideResult = TryGetChar(message, 54);
        var quantityResult = TryGetDecimal(message, 38);
        var priceResult = TryGetDecimal(message, 44);

        return new ParsedFixOrder(
            clOrdIdResult.Value,
            symbolResult.Value,
            sideResult.Value,
            quantityResult.Value,
            priceResult.Value,
            ClOrdIdFormatInvalid: clOrdIdResult.InvalidFormat,
            SymbolFormatInvalid: symbolResult.InvalidFormat,
            SideFormatInvalid: sideResult.InvalidFormat,
            QuantityFormatInvalid: quantityResult.InvalidFormat,
            PriceFormatInvalid: priceResult.InvalidFormat);
    }

    private OrderInput BuildFallbackOrder(ParsedFixOrder parsed)
    {
        var clOrdId = string.IsNullOrWhiteSpace(parsed.ClOrdId)
            ? BuildFallbackClOrdId()
            : parsed.ClOrdId.Trim();

        var symbol = string.IsNullOrWhiteSpace(parsed.Symbol)
            ? "UNKNOWN"
            : parsed.Symbol.Trim().ToUpperInvariant();

        var side = parsed.Side == '2' ? OrderSide.Venda : OrderSide.Compra;

        var quantity = 0;
        if (parsed.Quantity.HasValue && parsed.Quantity.Value > 0m)
        {
            var integerQuantity = decimal.Truncate(parsed.Quantity.Value);
            if (integerQuantity <= int.MaxValue)
            {
                quantity = (int)integerQuantity;
            }
        }

        var price = parsed.Price ?? 0m;

        return new OrderInput(clOrdId, symbol, side, quantity, price);
    }

    private void SendExecutionReport(SessionID sessionId, OrderInput order, bool accepted, string text, decimal exposureSnapshot)
    {
        var orderId = BuildOrderId();
        var execId = BuildExecId();
        var execType = accepted ? ExecType.NEW : ExecType.REJECTED;
        var ordStatus = accepted ? OrdStatus.NEW : OrdStatus.REJECTED;
        var side = order.Side == OrderSide.Compra ? Side.BUY : Side.SELL;

        var report = new QuickFix.FIX44.ExecutionReport(
            new OrderID(orderId),
            new ExecID(execId),
            new ExecType(execType),
            new OrdStatus(ordStatus),
            new Symbol(order.Symbol),
            new Side(side),
            new LeavesQty(accepted ? order.Quantity : 0m),
            new CumQty(0m),
            new AvgPx(0m));

        report.ClOrdID = new ClOrdID(order.ClOrdId);
        report.OrderQty = new OrderQty(order.Quantity);
        report.Price = new Price(order.Price);
        report.Text = new Text(text);

        var sent = Session.SendToTarget(report, sessionId);
        if (!sent)
        {
            _logger.LogWarning("Nao foi possivel enviar ExecutionReport para ClOrdID={ClOrdId}", order.ClOrdId);
            return;
        }

        _logger.LogInformation(
            "ExecutionReport enviado: ClOrdID={ClOrdId}, ExecType={ExecType}, OrdStatus={OrdStatus}, Exposure={Exposure}",
            order.ClOrdId,
            accepted ? "New" : "Rejected",
            accepted ? "New" : "Rejected",
            exposureSnapshot);
    }

    private SessionSettings BuildSessionSettings()
    {
        var storePath = Path.Combine(_environment.ContentRootPath, _fixOptions.StorePath);
        var logPath = Path.Combine(_environment.ContentRootPath, _fixOptions.LogPath);

        Directory.CreateDirectory(storePath);
        Directory.CreateDirectory(logPath);

        var settingsText = new StringBuilder()
            .AppendLine("[DEFAULT]")
            .AppendLine("ConnectionType=acceptor")
            .AppendLine("StartTime=00:00:00")
            .AppendLine("EndTime=23:59:59")
            .AppendLine($"HeartBtInt={_fixOptions.HeartBtInt}")
            .AppendLine("UseDataDictionary=N")
            .AppendLine("ResetOnLogon=Y")
            .AppendLine("ResetOnLogout=Y")
            .AppendLine("ResetOnDisconnect=Y")
            .AppendLine($"FileStorePath={storePath}")
            .AppendLine($"FileLogPath={logPath}")
            .AppendLine()
            .AppendLine("[SESSION]")
            .AppendLine("BeginString=FIX.4.4")
            .AppendLine($"SenderCompID={_fixOptions.SenderCompId}")
            .AppendLine($"TargetCompID={_fixOptions.TargetCompId}")
            .AppendLine($"SocketAcceptHost={_fixOptions.Host}")
            .AppendLine($"SocketAcceptPort={_fixOptions.Port}")
            .ToString();

        return new SessionSettings(new StringReader(settingsText));
    }

    private ParseStringResult TryGetString(FieldMap map, int tag)
    {
        if (!map.IsSetField(tag))
        {
            return new ParseStringResult(null, false);
        }

        try
        {
            return new ParseStringResult(map.GetString(tag), false);
        }
        catch (FieldConvertError ex)
        {
            _logger.LogWarning(ex, "Valor invalido para tag {Tag}.", tag);
            return new ParseStringResult(null, true);
        }
    }

    private ParseCharResult TryGetChar(FieldMap map, int tag)
    {
        if (!map.IsSetField(tag))
        {
            return new ParseCharResult(null, false);
        }

        try
        {
            return new ParseCharResult(map.GetChar(tag), false);
        }
        catch (FieldConvertError ex)
        {
            _logger.LogWarning(ex, "Valor invalido para tag {Tag}.", tag);
            return new ParseCharResult(null, true);
        }
    }

    private ParseDecimalResult TryGetDecimal(FieldMap map, int tag)
    {
        if (!map.IsSetField(tag))
        {
            return new ParseDecimalResult(null, false);
        }

        try
        {
            return new ParseDecimalResult(map.GetDecimal(tag), false);
        }
        catch (FieldConvertError ex)
        {
            _logger.LogWarning(ex, "Valor invalido para tag {Tag}.", tag);
            return new ParseDecimalResult(null, true);
        }
    }

    private string BuildFallbackClOrdId()
    {
        var seq = Interlocked.Increment(ref _fallbackOrderSequence) % 1000;
        return $"MISSING{DateTime.UtcNow:yyyyMMddHHmmssfff}{seq:000}";
    }

    private string BuildOrderId()
    {
        var seq = Interlocked.Increment(ref _orderSequence) % 100000;
        return $"AORD{DateTime.UtcNow:yyyyMMddHHmmssfff}{seq:00000}";
    }

    private string BuildExecId()
    {
        var seq = Interlocked.Increment(ref _executionSequence) % 100000;
        return $"AEXE{DateTime.UtcNow:yyyyMMddHHmmssfff}{seq:00000}";
    }

    private readonly record struct ParseStringResult(string? Value, bool InvalidFormat);

    private readonly record struct ParseCharResult(char? Value, bool InvalidFormat);

    private readonly record struct ParseDecimalResult(decimal? Value, bool InvalidFormat);
}
