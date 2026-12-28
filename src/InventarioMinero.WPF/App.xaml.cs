using InventarioMinero.BLL.Services.Implementations;
using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.DAL;
using InventarioMinero.DAL.Context;
using InventarioMinero.WPF.ViewModels;
using InventarioMinero.WPF.Views;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace InventarioMinero.WPF;

public partial class App : Application
{
    private IHost _host = null!;

    public static string ConnectionStringActiva { get; private set; } = string.Empty;
    public static string ServidorSqlDescripcion { get; private set; } = "SQL Server Local • InventarioMineroDoradoSA";

    private static string ResolverConnectionStringLocal(string? rawConnStr)
    {
        var fallback = "Server=.;Database=InventarioMineroDoradoSA;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;MultipleActiveResultSets=True;";
        var builder = new SqlConnectionStringBuilder(string.IsNullOrWhiteSpace(rawConnStr) ? fallback : rawConnStr);

        var ds = (builder.DataSource ?? string.Empty).Trim();
        var esAliasLocal = ds.Equals(".", StringComparison.OrdinalIgnoreCase)
            || ds.Equals("(local)", StringComparison.OrdinalIgnoreCase)
            || ds.Equals("localhost", StringComparison.OrdinalIgnoreCase);

        if (esAliasLocal)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL");
                if (key != null)
                {
                    var nombres = key.GetValueNames();
                    bool tieneDefault = nombres.Any(n => n.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase));
                    if (!tieneDefault && nombres.Length > 0)
                    {
                        var preferida = nombres.FirstOrDefault(n => n.Equals("SQLEXPRESS", StringComparison.OrdinalIgnoreCase)) ?? nombres[0];
                        builder.DataSource = $".\\{preferida}";
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Aviso al detectar instancia SQL local: {ex.Message}");
            }
        }

        ConnectionStringActiva = builder.ConnectionString;
        var catalogo = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "InventarioMineroDoradoSA" : builder.InitialCatalog;
        ServidorSqlDescripcion = $"{Environment.MachineName} ({builder.DataSource}) • {catalogo}";
        return ConnectionStringActiva;
    }

    private static void Log(string msg)
    {
        try
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup.log");
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {msg}{Environment.NewLine}");
        }
        catch { }
    }

    public static bool EsModoDia { get; private set; }

    public static void AplicarTema(bool modoDia)
    {
        EsModoDia = modoDia;
        var themeUri = new Uri(
            modoDia ? "Resources/Themes/LightGoldTheme.xaml" : "Resources/Themes/DarkGoldTheme.xaml",
            UriKind.Relative);

        var dicts = Current.Resources.MergedDictionaries;
        if (dicts.Count > 0)
        {
            dicts[0] = new ResourceDictionary { Source = themeUri };
        }

        try
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "theme.cfg");
            File.WriteAllText(path, modoDia ? "light" : "dark");
        }
        catch { }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var themePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "theme.cfg");
            if (File.Exists(themePath) && File.ReadAllText(themePath).Trim() == "light")
            {
                AplicarTema(true);
            }
        }
        catch { }

        Log("OnStartup iniciado");
        DispatcherUnhandledException += (s, args) =>
        {
            Log($"DispatcherUnhandledException: {args.Exception}");
        };
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            Log($"UnhandledException: {args.ExceptionObject}");
        };

        // Prevenir que WPF cierre la aplicación al ceder el hilo durante operaciones asíncronas iniciales
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            Log("Creando Host...");
            _host = Host.CreateDefaultBuilder()
                .ConfigureAppConfiguration(cfg =>
                {
                    var baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    cfg.SetBasePath(baseDir)
                       .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
                })
                .ConfigureServices((ctx, services) =>
                {
                    var connStr = ResolverConnectionStringLocal(ctx.Configuration.GetConnectionString("InventarioDB"));
                    Log($"Cadena SQL resuelta: {ServidorSqlDescripcion}");

                    // ── DAL (Scoped para compartir transacción y evitar DbContext cautivos) ──
                    services.AddDbContext<InventarioDbContext>(opt =>
                        opt.UseSqlServer(connStr));

                    // ── BLL ──────────────────────────────────────
                    services.AddScoped<IUsuarioService, UsuarioService>();
                    services.AddScoped<ICatalogoService, CatalogoService>();
                    services.AddScoped<IHerramientaService, HerramientaService>();
                    services.AddScoped<IStockService, StockService>();
                    services.AddScoped<IMovimientoService, MovimientoService>();
                    services.AddScoped<IEPPService, EPPService>();
                    services.AddScoped<IRequerimientoService, RequerimientoService>();
                    services.AddScoped<IEmpleadoService, EmpleadoService>();
                    services.AddScoped<IAsignacionService, AsignacionService>();
                    services.AddScoped<IEntregaEPPService, EntregaEPPService>();

                    // ── WPF ViewModels & Views ───────────────────
                    services.AddTransient<LoginViewModel>();
                    services.AddTransient<LoginWindow>();
                    services.AddSingleton<HerramientasViewModel>();
                    services.AddTransient<HerramientasView>();
                    services.AddSingleton<EPPViewModel>();
                    services.AddTransient<EPPView>();
                    services.AddSingleton<RequerimientosViewModel>();
                    services.AddTransient<RequerimientosView>();
                    services.AddSingleton<MovimientosViewModel>();
                    services.AddTransient<MovimientosView>();
                    services.AddSingleton<AsignacionesViewModel>();
                    services.AddTransient<AsignacionesView>();
                    services.AddSingleton<EntregasEPPViewModel>();
                    services.AddTransient<EntregasEPPView>();
                    services.AddSingleton<EmpleadosViewModel>();
                    services.AddTransient<EmpleadosView>();
                    services.AddSingleton<UsuariosViewModel>();
                    services.AddTransient<UsuariosView>();
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            Log("Iniciando host.StartAsync()...");
            await _host.StartAsync();
            Log("Host iniciado con éxito.");

            // ── INICIALIZACIÓN Y SEEDING DE BASE DE DATOS ─────────
            Log("Verificando DbInitializer...");
            using (var scope = _host.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<InventarioDbContext>();
                await DbInitializer.InitializeAsync(db);
            }
            Log("DbInitializer completado.");

            // ── FLUJO DE AUTENTICACIÓN: LOGIN WINDOW ─────────────
            Log("Creando LoginWindow...");
            var loginWindow = _host.Services.GetRequiredService<LoginWindow>();
            var loginVm = (LoginViewModel)loginWindow.DataContext;
            Log("Mostrando LoginWindow (ShowDialog)...");

            bool? loginResult = loginWindow.ShowDialog();
            Log($"LoginWindow cerrado con resultado: {loginResult}");

            if (loginResult == true && loginVm.UsuarioAutenticado != null)
            {
                Log("Login exitoso. Creando MainWindow...");
                var mainWindow = _host.Services.GetRequiredService<MainWindow>();
                mainWindow.ConfigurarUsuario(loginVm.UsuarioAutenticado);
                MainWindow = mainWindow;
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                mainWindow.Show();
                Log("MainWindow mostrada.");
            }
            else
            {
                Log("Login cancelado o cerrado. Finalizando aplicación.");
                Shutdown();
            }
        }
        catch (Exception ex)
        {
            Log($"EXCEPCIÓN CRÍTICA EN ONSTARTUP: {ex}");
            MessageBox.Show(
                $"Error crítico al iniciar la aplicación:\n\n{ex.Message}\n\nDetalles:\n{ex.InnerException?.Message}",
                "Error en Planta Minera Dorado S.A.",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown();
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host != null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
        base.OnExit(e);
    }

    public static T GetService<T>() where T : class
    {
        var app = (App)Current;
        return app._host.Services.GetRequiredService<T>();
    }
}
