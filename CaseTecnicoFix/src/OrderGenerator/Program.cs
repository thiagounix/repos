using OrderGenerator.Domain;
using OrderGenerator.Fix;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddSingleton<OrderValidationService>();
builder.Services.Configure<FixConnectionOptions>(builder.Configuration.GetSection("FixConnection"));
builder.Services.AddSingleton<QuickFixOrderSender>();
builder.Services.AddSingleton<IFixOrderSender>(sp => sp.GetRequiredService<QuickFixOrderSender>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<QuickFixOrderSender>());

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStaticFiles();

app.UseRouting();

app.UseAuthorization();

app.MapRazorPages();

app.Run();
