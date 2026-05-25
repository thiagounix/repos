using OrderAccumulator.Domain;
using OrderAccumulator.Fix;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.Configure<FixAcceptorOptions>(builder.Configuration.GetSection("FixConnection"));
builder.Services.Configure<ExposureOptions>(builder.Configuration.GetSection("Exposure"));
builder.Services.AddSingleton<OrderValidationService>();
builder.Services.AddSingleton(sp =>
{
    var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ExposureOptions>>();
    return new ExposureBook(options.Value.LimitPerSymbol);
});
builder.Services.AddSingleton<FixOrderAccumulatorService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<FixOrderAccumulatorService>());

var host = builder.Build();
host.Run();
