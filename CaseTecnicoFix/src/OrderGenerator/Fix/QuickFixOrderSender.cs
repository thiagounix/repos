using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Options;
using QuickFix;
using QuickFix.Fields;
using QuickFix.Fields.Converters;
using QuickFix.Logger;
using QuickFix.Store;
using QuickFix.Transport;
using OrderGenerator.Domain;

namespace OrderGenerator.Fix;

public interface IFixOrderSender
{
    Task<FixSendResult> SendNewOrderAsync(OrderInput order, CancellationToken cancellationToken = default);
}

public sealed record FixSendResult(
    bool RequestSent,
    bool HasExecutionReport,
    string Message,
    string? ClOrdId = null,
    string? ExecType = null,
    string? OrdStatus = null,
    string? ReportText = null);

internal sealed record ExecutionReportPayload(string ClOrdId, char ExecType, char OrdStatus, string? Text);

public sealed class FixConnectionOptions
{
    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 5001;

    public string SenderCompId { get; set; } = "ORDERGENERATOR";

    public string TargetCompId { get; set; } = "ORDERACCUMULATOR";

    public int HeartBtInt { get; set; } = 30;

    public int ReconnectInterval { get; set; } = 5;

    public int ExecutionTimeoutSeconds { get; set; } = 5;

    public string StorePath { get; set; } = "fix_store";

    public string LogPath { get; set; } = "fix_log";
}

public sealed class QuickFixOrderSender : IHostedService, IFixOrderSender, IApplication
{
    private readonly ILogger<QuickFixOrderSender> _logger;
    private readonly IWebHostEnvironment _environment;
    private readonly FixConnectionOptions _options;
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ExecutionReportPayload>> _pendingReports = new();

    private SocketInitiator? _initiator;
    private SessionID? _sessionId;
    private bool _isLoggedOn;
    private int _sequence;

    public QuickFixOrderSender(
        ILogger<QuickFixOrderSender> logger,
        IWebHostEnvironment environment,
        IOptions<FixConnectionOptions> options)
    {
        _logger = logger;
        _environment = environment;
        _options = options.Value;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var settings = BuildSessionSettings();
            var storeFactory = new FileStoreFactory(settings);
            var logFactory = new FileLogFactory(settings);

            _initiator = new SocketInitiator(this, storeFactory, settings, logFactory);
            _initiator.Start();

            _logger.LogInformation(
                "Initiator FIX inicializado. SenderCompID={SenderCompId}, TargetCompID={TargetCompId}, Host={Host}, Port={Port}",
                _options.SenderCompId,
                _options.TargetCompId,
                _options.Host,
                _options.Port);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao iniciar sessao FIX do OrderGenerator.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_initiator is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            _initiator.Stop();
            (_initiator as IDisposable)?.Dispose();
            _logger.LogInformation("Initiator FIX encerrado.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao encerrar initiator FIX.");
        }

        return Task.CompletedTask;
    }

    public async Task<FixSendResult> SendNewOrderAsync(OrderInput order, CancellationToken cancellationToken = default)
    {
        SessionID? sessionId;
        bool isLoggedOn;

        lock (_sync)
        {
            sessionId = _sessionId;
            isLoggedOn = _isLoggedOn;
        }

        if (sessionId is null)
        {
            return new FixSendResult(
                false,
                false,
                "Sessao FIX ainda nao criada. Aguarde a inicializacao do initiator.");
        }

        if (!isLoggedOn)
        {
            return new FixSendResult(
                false,
                false,
                "Sessao FIX criada, mas sem logon ativo no momento.");
        }

        if (!TryToFixSide(order.Side, out var side))
        {
            return new FixSendResult(false, false, "Lado invalido para envio FIX.");
        }

        var clOrdId = BuildClOrdId();

        var newOrder = new QuickFix.FIX44.NewOrderSingle(
            new ClOrdID(clOrdId),
            new Symbol(order.Symbol),
            new Side(side),
            new TransactTime(DateTime.UtcNow),
            new OrdType(OrdType.LIMIT));

        newOrder.OrderQty = new OrderQty(order.Quantity);
        newOrder.Price = new Price(order.Price);

        var reportTcs = new TaskCompletionSource<ExecutionReportPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingReports[clOrdId] = reportTcs;

        try
        {
            var sent = Session.SendToTarget(newOrder, sessionId);
            if (!sent)
            {
                _pendingReports.TryRemove(clOrdId, out _);
                return new FixSendResult(false, false, "Nao foi possivel encaminhar o NewOrderSingle.", clOrdId);
            }
        }
        catch (SessionNotFound ex)
        {
            _pendingReports.TryRemove(clOrdId, out _);
            _logger.LogWarning(ex, "Sessao FIX nao encontrada para envio.");
            return new FixSendResult(false, false, "Sessao FIX nao encontrada para envio.", clOrdId);
        }
        catch (Exception ex)
        {
            _pendingReports.TryRemove(clOrdId, out _);
            _logger.LogError(ex, "Erro ao enviar NewOrderSingle.");
            return new FixSendResult(false, false, "Erro ao enviar NewOrderSingle.", clOrdId);
        }

        _logger.LogInformation(
            "NewOrderSingle enviado. ClOrdID={ClOrdId}, Symbol={Symbol}, Side={Side}, Qty={Qty}, Price={Price}",
            clOrdId,
            order.Symbol,
            order.Side,
            order.Quantity,
            order.Price);

        var timeoutTask = Task.Delay(TimeSpan.FromSeconds(_options.ExecutionTimeoutSeconds), cancellationToken);
        var completed = await Task.WhenAny(reportTcs.Task, timeoutTask);

        if (completed != reportTcs.Task)
        {
            _pendingReports.TryRemove(clOrdId, out _);
            return new FixSendResult(
                true,
                false,
                $"Ordem enviada, mas sem ExecutionReport em {_options.ExecutionTimeoutSeconds}s.",
                clOrdId);
        }

        var payload = await reportTcs.Task;
        _pendingReports.TryRemove(clOrdId, out _);

        var execType = ToExecTypeLabel(payload.ExecType);
        var ordStatus = ToOrdStatusLabel(payload.OrdStatus);
        var reportText = string.IsNullOrWhiteSpace(payload.Text) ? "-" : payload.Text;

        var userMessage = $"ExecutionReport recebido: ExecType={execType}, OrdStatus={ordStatus}, Text={reportText}";

        return new FixSendResult(
            true,
            true,
            userMessage,
            clOrdId,
            execType,
            ordStatus,
            payload.Text);
    }

    public void OnCreate(SessionID sessionID)
    {
        lock (_sync)
        {
            _sessionId = sessionID;
        }

        _logger.LogInformation("Sessao FIX criada: {SessionId}", sessionID);
    }

    public void OnLogon(SessionID sessionID)
    {
        lock (_sync)
        {
            _sessionId = sessionID;
            _isLoggedOn = true;
        }

        _logger.LogInformation("Logon FIX realizado: {SessionId}", sessionID);
    }

    public void OnLogout(SessionID sessionID)
    {
        lock (_sync)
        {
            _isLoggedOn = false;
        }

        _logger.LogInformation("Logout FIX realizado: {SessionId}", sessionID);
    }

    public void ToAdmin(Message message, SessionID sessionID)
    {
    }

    public void FromAdmin(Message message, SessionID sessionID)
    {
    }

    public void ToApp(Message message, SessionID sessionId)
    {
    }

    public void FromApp(Message message, SessionID sessionID)
    {
        if (!message.Header.IsSetField(35))
        {
            return;
        }

        var msgType = message.Header.GetString(35);
        if (!string.Equals(msgType, "8", StringComparison.Ordinal))
        {
            return;
        }

        if (!TryGetExecutionReportPayload(message, out var payload))
        {
            return;
        }

        if (_pendingReports.TryGetValue(payload.ClOrdId, out var pending))
        {
            pending.TrySetResult(payload);
        }
    }

    private bool TryGetExecutionReportPayload(Message message, out ExecutionReportPayload payload)
    {
        payload = default!;

        try
        {
            if (!message.IsSetField(11) || !message.IsSetField(150) || !message.IsSetField(39))
            {
                return false;
            }

            var clOrdId = message.GetString(11);
            if (string.IsNullOrWhiteSpace(clOrdId))
            {
                return false;
            }

            var execType = message.GetChar(150);
            var ordStatus = message.GetChar(39);
            var text = message.IsSetField(58) ? message.GetString(58) : null;

            payload = new ExecutionReportPayload(clOrdId, execType, ordStatus, text);
            return true;
        }
        catch (FieldConvertError ex)
        {
            _logger.LogWarning(ex, "ExecutionReport recebido com campo invalido.");
            return false;
        }
    }

    private SessionSettings BuildSessionSettings()
    {
        var storePath = Path.Combine(_environment.ContentRootPath, _options.StorePath);
        var logPath = Path.Combine(_environment.ContentRootPath, _options.LogPath);

        Directory.CreateDirectory(storePath);
        Directory.CreateDirectory(logPath);

        var settingsText = new StringBuilder()
            .AppendLine("[DEFAULT]")
            .AppendLine("ConnectionType=initiator")
            .AppendLine("StartTime=00:00:00")
            .AppendLine("EndTime=23:59:59")
            .AppendLine($"HeartBtInt={_options.HeartBtInt}")
            .AppendLine($"ReconnectInterval={_options.ReconnectInterval}")
            .AppendLine("UseDataDictionary=N")
            .AppendLine("ResetOnLogon=Y")
            .AppendLine("ResetOnLogout=Y")
            .AppendLine("ResetOnDisconnect=Y")
            .AppendLine($"FileStorePath={storePath}")
            .AppendLine($"FileLogPath={logPath}")
            .AppendLine()
            .AppendLine("[SESSION]")
            .AppendLine("BeginString=FIX.4.4")
            .AppendLine($"SenderCompID={_options.SenderCompId}")
            .AppendLine($"TargetCompID={_options.TargetCompId}")
            .AppendLine($"SocketConnectHost={_options.Host}")
            .AppendLine($"SocketConnectPort={_options.Port}")
            .ToString();

        return new SessionSettings(new StringReader(settingsText));
    }

    private static bool TryToFixSide(string side, out char fixSide)
    {
        if (side.Equals("Compra", StringComparison.OrdinalIgnoreCase))
        {
            fixSide = Side.BUY;
            return true;
        }

        if (side.Equals("Venda", StringComparison.OrdinalIgnoreCase))
        {
            fixSide = Side.SELL;
            return true;
        }

        fixSide = '\0';
        return false;
    }

    private string BuildClOrdId()
    {
        var seq = Interlocked.Increment(ref _sequence) % 1000;
        return $"ORD{DateTime.UtcNow:yyyyMMddHHmmssfff}{seq:000}";
    }

    private static string ToExecTypeLabel(char value)
    {
        return value switch
        {
            '0' => "New",
            '8' => "Rejected",
            _ => value.ToString()
        };
    }

    private static string ToOrdStatusLabel(char value)
    {
        return value switch
        {
            '0' => "New",
            '8' => "Rejected",
            _ => value.ToString()
        };
    }
}
