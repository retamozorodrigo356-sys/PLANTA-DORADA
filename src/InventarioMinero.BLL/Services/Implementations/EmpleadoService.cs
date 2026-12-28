using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.DAL.Context;
using InventarioMinero.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace InventarioMinero.BLL.Services.Implementations;

public class EmpleadoService : IEmpleadoService
{
    private readonly InventarioDbContext _db;

    public EmpleadoService(InventarioDbContext db)
    {
        _db = db;
    }

    public async Task<IEnumerable<Empleado>> GetTodosAsync(bool soloActivos = true)
    {
        var query = _db.Empleados
            .Include(e => e.Cargo)
            .AsNoTracking();

        if (soloActivos)
            query = query.Where(e => e.Activo);

        return await query.OrderBy(e => e.Apellidos).ThenBy(e => e.Nombres).ToListAsync();
    }

    public async Task<Empleado?> GetPorIdAsync(int id)
    {
        return await _db.Empleados
            .Include(e => e.Cargo)
            .Include(e => e.Asignaciones)
            .Include(e => e.EntregasEPP)
            .FirstOrDefaultAsync(e => e.EmpleadoId == id);
    }

    public async Task<Empleado?> GetPorDNIAsync(string dni)
    {
        return await _db.Empleados
            .Include(e => e.Cargo)
            .FirstOrDefaultAsync(e => e.DNI.Trim() == dni.Trim());
    }

    private static bool EsDniValido(string? dni)
    {
        if (string.IsNullOrWhiteSpace(dni)) return false;
        var limpio = dni.Trim();
        return limpio.Length == 8 && limpio.All(char.IsDigit);
    }

    public async Task<(bool Exito, string Mensaje, Empleado? Empleado)> CrearAsync(Empleado empleado)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(empleado.Nombres) || string.IsNullOrWhiteSpace(empleado.Apellidos))
                return (false, "El nombre y apellidos son obligatorios.", null);

            if (!EsDniValido(empleado.DNI))
                return (false, "El DNI debe tener exactamente 8 dígitos numéricos válidos.", null);

            empleado.DNI = empleado.DNI.Trim();
            empleado.Nombres = empleado.Nombres.Trim();
            empleado.Apellidos = empleado.Apellidos.Trim();

            var existente = await GetPorDNIAsync(empleado.DNI);
            if (existente != null)
                return (false, $"Ya existe un empleado registrado con el DNI {empleado.DNI} ({existente.NombreCompleto}).", null);

            if (string.IsNullOrWhiteSpace(empleado.Codigo))
                empleado.Codigo = await GenerarCodigoAsync();
            else
                empleado.Codigo = empleado.Codigo.Trim();

            if (await _db.Empleados.AnyAsync(e => e.Codigo == empleado.Codigo))
                return (false, $"El código de empleado '{empleado.Codigo}' ya se encuentra registrado.", null);

            empleado.FechaCreacion = DateTime.Now;
            if (empleado.FechaIngreso == default)
                empleado.FechaIngreso = DateTime.Now;

            await _db.Empleados.AddAsync(empleado);
            await _db.SaveChangesAsync();

            return (true, $"Empleado '{empleado.NombreCompleto}' registrado exitosamente.", empleado);
        }
        catch (Exception ex)
        {
            return (false, $"Error al registrar empleado: {ex.Message}", null);
        }
    }

    public async Task<(bool Exito, string Mensaje)> ActualizarAsync(Empleado empleado)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(empleado.Nombres) || string.IsNullOrWhiteSpace(empleado.Apellidos))
                return (false, "El nombre y apellidos son obligatorios.");

            if (!EsDniValido(empleado.DNI))
                return (false, "El DNI debe tener exactamente 8 dígitos numéricos válidos.");

            var existente = await _db.Empleados.FindAsync(empleado.EmpleadoId);
            if (existente == null)
                return (false, "El empleado no existe.");

            var porDni = await GetPorDNIAsync(empleado.DNI);
            if (porDni != null && porDni.EmpleadoId != empleado.EmpleadoId)
                return (false, $"El DNI {empleado.DNI} ya está asignado a otro trabajador ({porDni.NombreCompleto}).");

            existente.Nombres = empleado.Nombres.Trim();
            existente.Apellidos = empleado.Apellidos.Trim();
            existente.DNI = empleado.DNI.Trim();
            existente.CargoId = empleado.CargoId;
            existente.Area = empleado.Area;
            existente.Telefono = empleado.Telefono;
            existente.Email = empleado.Email;
            if (empleado.FechaIngreso != default)
                existente.FechaIngreso = empleado.FechaIngreso;
            existente.Activo = empleado.Activo;

            await _db.SaveChangesAsync();

            return (true, "Empleado actualizado exitosamente.");
        }
        catch (Exception ex)
        {
            return (false, $"Error al actualizar empleado: {ex.Message}");
        }
    }

    public async Task<(bool Exito, string Mensaje)> ActivarDesactivarAsync(int empleadoId)
    {
        try
        {
            var emp = await _db.Empleados.FindAsync(empleadoId);
            if (emp == null)
                return (false, "El empleado no existe.");

            if (emp.Activo)
            {
                var tienePrestamosActivos = await _db.AsignacionesHerramienta
                    .AnyAsync(a => a.EmpleadoId == empleadoId && a.Estado == InventarioMinero.Models.Enums.EstadoAsignacion.Activo);
                if (tienePrestamosActivos)
                    return (false, $"No se puede desactivar a {emp.NombreCompleto} porque mantiene préstamos de herramientas activos sin devolver.");
            }

            emp.Activo = !emp.Activo;
            await _db.SaveChangesAsync();

            var estadoStr = emp.Activo ? "activado" : "desactivado";
            return (true, $"Empleado {emp.NombreCompleto} {estadoStr} correctamente.");
        }
        catch (Exception ex)
        {
            return (false, $"Error al cambiar estado del empleado: {ex.Message}");
        }
    }

    public async Task<string> GenerarCodigoAsync()
    {
        var total = await _db.Empleados.CountAsync();
        int siguiente = total + 1;
        string codigo;
        do
        {
            codigo = $"EMP-{siguiente:D3}";
            siguiente++;
        }
        while (await _db.Empleados.AnyAsync(e => e.Codigo == codigo));

        return codigo;
    }
}
