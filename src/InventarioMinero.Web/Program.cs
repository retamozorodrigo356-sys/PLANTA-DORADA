using InventarioMinero.BLL.Services.Implementations;
using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.DAL;
using InventarioMinero.DAL.Context;
using InventarioMinero.Web.Components;
using InventarioMinero.Web.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connStr = builder.Configuration.GetConnectionString("InventarioDB");

// DAL & BLL (reutilizando exactamente las mismas capas del sistema)
builder.Services.AddDbContext<InventarioDbContext>(opt =>
    opt.UseSqlServer(connStr, sql => sql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(2), null)));

builder.Services.AddScoped<IUsuarioService, UsuarioService>();
builder.Services.AddScoped<ICatalogoService, CatalogoService>();
builder.Services.AddScoped<IHerramientaService, HerramientaService>();
builder.Services.AddScoped<IStockService, StockService>();
builder.Services.AddScoped<IMovimientoService, MovimientoService>();
builder.Services.AddScoped<IEPPService, EPPService>();
builder.Services.AddScoped<IRequerimientoService, RequerimientoService>();
builder.Services.AddScoped<IEmpleadoService, EmpleadoService>();
builder.Services.AddScoped<IAsignacionService, AsignacionService>();
builder.Services.AddScoped<IEntregaEPPService, EntregaEPPService>();

// Sesión por circuito de navegador
builder.Services.AddScoped<UserSessionService>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

// Inicialización automática y migraciones con reintentos claros (para esperar a SQL Server sin quedarse mudo)
for (int intento = 1; intento <= 5; intento++)
{
    try
    {
        Console.WriteLine($"[InventarioMinero.Web] Verificando base de datos (intento {intento}/5)...");
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventarioDbContext>();
        await DbInitializer.InitializeAsync(db);
        Console.WriteLine("[InventarioMinero.Web] Base de datos InventarioMineroDoradoSA verificada e inicializada correctamente.");
        break;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[InventarioMinero.Web] Error SQL (intento {intento}/5): {ex.Message}");
        if (intento == 5) throw;
        await Task.Delay(2000);
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedHeadersOptions.KnownNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

app.UseStaticFiles();
app.UseAntiforgery();

app.MapGet("/health", () => Results.Ok(new { status = "ok", sistema = "Planta Minera Dorado S.A." }));

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
