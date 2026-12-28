using InventarioMinero.Models.Entities;

namespace InventarioMinero.Web.Services;

/// <summary>
/// Mantiene el estado de sesión del usuario autenticado por circuito Blazor Server.
/// </summary>
public class UserSessionService
{
    public Usuario? UsuarioActual { get; private set; }
    public bool EstaAutenticado => UsuarioActual != null;

    public int UsuarioId => UsuarioActual?.UsuarioId ?? 1;
    public string NombreCompleto => UsuarioActual?.Empleado != null
        ? $"{UsuarioActual.Empleado.Nombres} {UsuarioActual.Empleado.Apellidos}"
        : UsuarioActual?.NombreUsuario ?? "Usuario";

    public string RolNombre => UsuarioActual?.Rol?.Nombre ?? "Usuario";

    public bool EsAdmin => RolNombre.Equals("Administrador", StringComparison.OrdinalIgnoreCase);
    public bool EsSupervisor => RolNombre.Equals("Supervisor", StringComparison.OrdinalIgnoreCase);
    public bool EsAlmacenero => RolNombre.Equals("Almacenero", StringComparison.OrdinalIgnoreCase);

    public bool PuedeVerUsuarios => EsAdmin;
    public bool PuedeVerPersonal => EsAdmin || EsSupervisor;

    public event Action? OnChange;

    public void IniciarSesion(Usuario usuario)
    {
        UsuarioActual = usuario;
        OnChange?.Invoke();
    }

    public void CerrarSesion()
    {
        UsuarioActual = null;
        OnChange?.Invoke();
    }
}
