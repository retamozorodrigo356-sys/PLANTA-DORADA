using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.Models.Entities;
using InventarioMinero.Models.Enums;
using InventarioMinero.WPF.Helpers;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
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

    public string TextoEstadoBaseDatos => $"Base de Datos: SQL Server ({App.ServidorSqlDescripcion})";

    // ── Control de Acceso Web (Docker + Túnel HTTPS sobre SQL Server local) ──
    [ObservableProperty]
    private bool _modalDockerAbierto;

    [ObservableProperty]
    private bool _dockerActivo;

    [ObservableProperty]
    private bool _dockerEnlaceVerificado;

    [ObservableProperty]
    private bool _dockerOcupado;

    [ObservableProperty]
    private string _dockerUrlPublica = string.Empty;

    [ObservableProperty]
    private string _dockerMensajeEstado = "Servidor web apagado. El sistema funciona localmente en esta PC.";

    [ObservableProperty]
    private string _textoBotonCopiarLink = "Copiar Link";

    public string TextoBotonHeaderDocker => DockerOcupado
        ? "Docker..."
        : (DockerActivo ? (DockerEnlaceVerificado ? "Web Activa (Link)" : "Web Local (DNS...)") : "Acceso Web (Docker)");

    public string TextoBadgeEstadoDocker => DockerOcupado
        ? "● PROCESANDO..."
        : (DockerActivo ? (DockerEnlaceVerificado ? "● EN LÍNEA (VERIFICADO)" : "● SOLO LOCAL (DNS PENDIENTE)") : "● APAGADO");

    public bool TieneUrlDocker => !string.IsNullOrWhiteSpace(DockerUrlPublica);
    public bool MostrarBotonEncenderDocker => !DockerActivo;
    public bool DockerNoOcupado => !DockerOcupado;

    partial void OnDockerActivoChanged(bool value)
    {
        OnPropertyChanged(nameof(TextoBotonHeaderDocker));
        OnPropertyChanged(nameof(TextoBadgeEstadoDocker));
        OnPropertyChanged(nameof(MostrarBotonEncenderDocker));
    }

    partial void OnDockerEnlaceVerificadoChanged(bool value)
    {
        OnPropertyChanged(nameof(TextoBotonHeaderDocker));
        OnPropertyChanged(nameof(TextoBadgeEstadoDocker));
    }

    partial void OnDockerOcupadoChanged(bool value)
    {
        OnPropertyChanged(nameof(TextoBotonHeaderDocker));
        OnPropertyChanged(nameof(TextoBadgeEstadoDocker));
        OnPropertyChanged(nameof(DockerNoOcupado));
    }

    partial void OnDockerUrlPublicaChanged(string value)
    {
        OnPropertyChanged(nameof(TieneUrlDocker));
    }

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
        _ = RefrescarEstadoDockerAsync();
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
    private async Task AbrirModalDockerAsync()
    {
        ModalDockerAbierto = true;
        if (!DockerOcupado)
        {
            await RefrescarEstadoDockerAsync();
        }
    }

    [RelayCommand]
    private void CerrarModalDocker()
    {
        ModalDockerAbierto = false;
    }

    [RelayCommand]
    private async Task RefrescarEstadoDockerAsync()
    {
        if (DockerOcupado) return;
        DockerOcupado = true;
        try
        {
            DockerMensajeEstado = "Verificando contenedor local y DNS público de Cloudflare...";
            var estado = await DockerWebService.ObtenerEstadoAsync();
            DockerActivo = estado.Activo;
            DockerEnlaceVerificado = estado.EnlaceVerificado;
            DockerUrlPublica = estado.UrlPublica ?? string.Empty;
            DockerMensajeEstado = estado.Detalle;
        }
        catch (Exception ex)
        {
            DockerMensajeEstado = $"No se pudo consultar el estado de Docker: {ex.Message}";
        }
        finally
        {
            DockerOcupado = false;
        }
    }

    [RelayCommand]
    private async Task EncenderDockerAsync()
    {
        if (DockerOcupado) return;
        DockerOcupado = true;
        DockerEnlaceVerificado = false;
        try
        {
            var progreso = new Progress<string>(msg => DockerMensajeEstado = msg);
            var resultado = await DockerWebService.EncenderAsync(progreso);
            DockerActivo = resultado.Ok;
            DockerEnlaceVerificado = resultado.EnlaceVerificado;
            DockerUrlPublica = resultado.UrlPublica ?? string.Empty;
            DockerMensajeEstado = resultado.Mensaje;

            if (!string.IsNullOrWhiteSpace(DockerUrlPublica))
            {
                try
                {
                    Clipboard.SetText(DockerUrlPublica);
                    TextoBotonCopiarLink = "¡Copiado!";
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(2500);
                        Application.Current?.Dispatcher.Invoke(() => TextoBotonCopiarLink = "Copiar Link");
                    });
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            DockerMensajeEstado = $"Error inesperado al encender Docker: {ex.Message}";
        }
        finally
        {
            DockerOcupado = false;
        }
    }

    [RelayCommand]
    private async Task ApagarDockerAsync()
    {
        if (DockerOcupado) return;
        DockerOcupado = true;
        try
        {
            var progreso = new Progress<string>(msg => DockerMensajeEstado = msg);
            var resultado = await DockerWebService.ApagarAsync(progreso);
            if (resultado.Ok)
            {
                DockerActivo = false;
                DockerEnlaceVerificado = false;
                DockerUrlPublica = string.Empty;
            }
            DockerMensajeEstado = resultado.Mensaje;
        }
        catch (Exception ex)
        {
            DockerMensajeEstado = $"Error al apagar Docker: {ex.Message}";
        }
        finally
        {
            DockerOcupado = false;
        }
    }

    [RelayCommand]
    private async Task ConfigurarSqlDockerAsync()
    {
        if (DockerOcupado) return;
        var raiz = DockerWebService.EncontrarRaizProyecto();
        if (string.IsNullOrWhiteSpace(raiz))
        {
            DockerMensajeEstado = "No se encontró la carpeta del proyecto (docker-compose.yml).";
            return;
        }

        DockerOcupado = true;
        DockerMensajeEstado = "Configurando SQL Server para Docker (acepte el permiso de Administrador)...";
        try
        {
            var res = await DockerWebService.ConfigurarSqlConUacAsync(raiz);
            DockerMensajeEstado = res.Mensaje;
        }
        finally
        {
            DockerOcupado = false;
        }
    }

    [RelayCommand]
    private void CopiarLinkDocker()
    {
        if (string.IsNullOrWhiteSpace(DockerUrlPublica)) return;
        try
        {
            Clipboard.SetText(DockerUrlPublica);
            TextoBotonCopiarLink = "¡Copiado!";
            _ = Task.Run(async () =>
            {
                await Task.Delay(2000);
                Application.Current?.Dispatcher.Invoke(() => TextoBotonCopiarLink = "Copiar Link");
            });
        }
        catch (Exception ex)
        {
            DockerMensajeEstado = $"No se pudo copiar al portapapeles: {ex.Message}";
        }
    }

    [RelayCommand]
    private void AbrirLinkDocker()
    {
        var url = !string.IsNullOrWhiteSpace(DockerUrlPublica)
            ? DockerUrlPublica
            : DockerWebService.LocalWebUrl;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            DockerMensajeEstado = $"No se pudo abrir el navegador: {ex.Message}";
        }
    }

    [RelayCommand]
    private void AbrirLocalDocker()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = DockerWebService.LocalWebUrl, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            DockerMensajeEstado = $"No se pudo abrir el navegador: {ex.Message}";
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
