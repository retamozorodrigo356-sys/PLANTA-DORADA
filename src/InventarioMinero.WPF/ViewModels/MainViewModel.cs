using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.Models.Entities;
using InventarioMinero.Models.Enums;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;

namespace InventarioMinero.WPF.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly HerramientasViewModel _herramientasViewModel;
    private readonly EPPViewModel _eppViewModel;
    private readonly RequerimientosViewModel _requerimientosViewModel;
    private readonly MovimientosViewModel _movimientosViewModel;
    private readonly AsignacionesViewModel _asignacionesViewModel;
    private readonly EntregasEPPViewModel _entregasEPPViewModel;
    private readonly EmpleadosViewModel _empleadosViewModel;
    private readonly UsuariosViewModel _usuariosViewModel;

    [ObservableProperty]
    private bool _esModoDia = App.EsModoDia;

    public string TextoBotonTema => EsModoDia ? "🌙 Modo Noche" : "☀️ Modo Día";

    partial void OnEsModoDiaChanged(bool value)
    {
        OnPropertyChanged(nameof(TextoBotonTema));
    }

    [ObservableProperty]
    private Usuario? _usuarioActual;

    [ObservableProperty]
    private string _nombreCompleto = "Administrador Planta";

    [ObservableProperty]
    private string _rolNombre = "Administrador";

    [ObservableProperty]
    private string _terminalNombre = "PC-TERMINAL-01 (LAN)";

    [ObservableProperty]
    private string _seccionActual = "Dashboard";

    [ObservableProperty]
    private object? _currentView;

    // Roles y Permisos
    [ObservableProperty]
    private bool _esAdmin = true;

    [ObservableProperty]
    private bool _esAlmacenero = false;

    [ObservableProperty]
    private bool _esSupervisor = false;

    [ObservableProperty]
    private bool _puedeVerUsuarios = true;

    [ObservableProperty]
    private bool _puedeVerPersonal = true;

    // Métricas dinámicas para Dashboard General (Prioridad Operativa de Pañol y Almacén)
    [ObservableProperty]
    private int _dashPrestamosActivos = 0;

    [ObservableProperty]
    private int _dashEntregasEPPHoy = 0;

    [ObservableProperty]
    private int _dashTotalHerramientas = 0;

    [ObservableProperty]
    private decimal _dashStockHerramientas = 0;

    [ObservableProperty]
    private int _dashTotalEPPs = 0;

    [ObservableProperty]
    private decimal _dashStockEPPs = 0;

    [ObservableProperty]
    private int _dashStockBajoTotal = 0;

    public HerramientasViewModel HerramientasVm => _herramientasViewModel;
    public EPPViewModel EPPVm => _eppViewModel;
    public RequerimientosViewModel RequerimientosVm => _requerimientosViewModel;
    public MovimientosViewModel MovimientosVm => _movimientosViewModel;
    public AsignacionesViewModel AsignacionesVm => _asignacionesViewModel;
    public EntregasEPPViewModel EntregasEPPVm => _entregasEPPViewModel;
    public EmpleadosViewModel EmpleadosVm => _empleadosViewModel;
    public UsuariosViewModel UsuariosVm => _usuariosViewModel;

    public MainViewModel(
        IServiceScopeFactory scopeFactory,
        HerramientasViewModel herramientasViewModel, 
        EPPViewModel eppViewModel,
        RequerimientosViewModel requerimientosViewModel,
        MovimientosViewModel movimientosViewModel,
        AsignacionesViewModel asignacionesViewModel,
        EntregasEPPViewModel entregasEPPViewModel,
        EmpleadosViewModel empleadosViewModel,
        UsuariosViewModel usuariosViewModel)
    {
        _scopeFactory = scopeFactory;
        _herramientasViewModel = herramientasViewModel;
        _eppViewModel = eppViewModel;
        _requerimientosViewModel = requerimientosViewModel;
        _movimientosViewModel = movimientosViewModel;
        _asignacionesViewModel = asignacionesViewModel;
        _entregasEPPViewModel = entregasEPPViewModel;
        _empleadosViewModel = empleadosViewModel;
        _usuariosViewModel = usuariosViewModel;
    }

    public void Inicializar(Usuario usuario)
    {
        UsuarioActual = usuario;
        NombreCompleto = usuario.Empleado != null 
            ? $"{usuario.Empleado.Nombres} {usuario.Empleado.Apellidos}"
            : usuario.NombreUsuario;
        RolNombre = usuario.Rol?.Nombre ?? "Usuario";

        // Determinar permisos jerárquicos
        EsAdmin = RolNombre.Equals("Administrador", StringComparison.OrdinalIgnoreCase);
        EsAlmacenero = RolNombre.Equals("Almacenero", StringComparison.OrdinalIgnoreCase);
        EsSupervisor = RolNombre.Equals("Supervisor", StringComparison.OrdinalIgnoreCase);

        // Control de acceso a módulos según rol
        PuedeVerUsuarios = EsAdmin;
        PuedeVerPersonal = EsAdmin || EsSupervisor;

        _movimientosViewModel.UsuarioActualId = usuario.UsuarioId;
        _asignacionesViewModel.UsuarioActualId = usuario.UsuarioId;
        _entregasEPPViewModel.UsuarioActualId = usuario.UsuarioId;
        _requerimientosViewModel.UsuarioActualId = usuario.UsuarioId;
        _usuariosViewModel.UsuarioActualId = usuario.UsuarioId;

        _ = ActualizarDashboardAsync();
    }

    [RelayCommand]
    public async Task ActualizarDashboardAsync()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var herramientaService = scope.ServiceProvider.GetRequiredService<IHerramientaService>();
            var eppService = scope.ServiceProvider.GetRequiredService<IEPPService>();
            var asignacionService = scope.ServiceProvider.GetRequiredService<IAsignacionService>();
            var entregaService = scope.ServiceProvider.GetRequiredService<IEntregaEPPService>();

            var herramientas = (await herramientaService.GetTodasAsync()).ToList();
            DashTotalHerramientas = herramientas.Count;
            DashStockHerramientas = herramientas.Sum(h => h.Stock?.CantidadActual ?? 0);
            int herramientasBajo = herramientas.Count(h => h.Stock != null && (h.Stock.CantidadActual - h.Stock.CantidadReservada) <= h.StockMinimo);

            var epps = (await eppService.GetTodosAsync()).ToList();
            DashTotalEPPs = epps.Count;
            DashStockEPPs = epps.Sum(e => e.StockActual);
            int eppsBajo = epps.Count(e => e.StockActual <= e.StockMinimo);

            DashStockBajoTotal = herramientasBajo + eppsBajo;

            // Prioridades operativas de almacén
            var todasAsignaciones = await asignacionService.GetTodasAsync();
            DashPrestamosActivos = todasAsignaciones.Count(a => a.Estado == EstadoAsignacion.Activo);

            var entregasHoy = await entregaService.GetTodasAsync(DateTime.Today, DateTime.Today.AddDays(1).AddTicks(-1));
            DashEntregasEPPHoy = entregasHoy.Count();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error al actualizar dashboard: {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task NavegarAsync(string destino)
    {
        // Validación de permisos por rol
        if (destino == "Usuarios" && !PuedeVerUsuarios)
        {
            MessageBox.Show("Acceso Restringido: El módulo de Usuarios y Accesos está reservado únicamente para el Administrador de Planta.",
                "Seguridad y Roles", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (destino == "Empleados" && !PuedeVerPersonal)
        {
            MessageBox.Show("Acceso Restringido: El módulo de Personal y Cargos está reservado para Administración y Supervisión.",
                "Seguridad y Roles", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SeccionActual = destino;

        if (destino == "Herramientas")
        {
            CurrentView = _herramientasViewModel;
            await _herramientasViewModel.InicializarAsync();
        }
        else if (destino == "EPP")
        {
            CurrentView = _eppViewModel;
            await _eppViewModel.InicializarAsync();
        }
        else if (destino == "Requerimientos")
        {
            CurrentView = _requerimientosViewModel;
            await _requerimientosViewModel.InicializarAsync();
        }
        else if (destino == "Movimientos")
        {
            CurrentView = _movimientosViewModel;
            await _movimientosViewModel.InicializarAsync();
        }
        else if (destino == "Asignaciones")
        {
            CurrentView = _asignacionesViewModel;
            await _asignacionesViewModel.InicializarAsync();
        }
        else if (destino == "EntregasEPP")
        {
            CurrentView = _entregasEPPViewModel;
            await _entregasEPPViewModel.InicializarAsync();
        }
        else if (destino == "Empleados")
        {
            CurrentView = _empleadosViewModel;
            await _empleadosViewModel.InicializarAsync();
        }
        else if (destino == "Usuarios")
        {
            CurrentView = _usuariosViewModel;
            await _usuariosViewModel.InicializarAsync();
        }
        else
        {
            CurrentView = null; // Dashboard
            await ActualizarDashboardAsync();
        }
    }

    [RelayCommand]
    private void AlternarTema()
    {
        var nuevoModo = !EsModoDia;
        App.AplicarTema(nuevoModo);
        EsModoDia = nuevoModo;
    }

    [RelayCommand]
    private void CerrarSesion(Window? window)
    {
        var result = MessageBox.Show(
            "¿Desea cerrar la sesión actual?",
            "Confirmación",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            System.Diagnostics.Process.Start(Environment.ProcessPath!);
            Application.Current.Shutdown();
        }
    }
}
