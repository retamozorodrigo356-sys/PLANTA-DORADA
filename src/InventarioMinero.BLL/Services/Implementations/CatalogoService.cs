using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.DAL.Context;
using InventarioMinero.Models.Entities;
using InventarioMinero.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace InventarioMinero.BLL.Services.Implementations;

public class CatalogoService : ICatalogoService
{
    private readonly InventarioDbContext _db;

    public CatalogoService(InventarioDbContext db)
    {
        _db = db;
    }

    public async Task<IEnumerable<Categoria>> GetCategoriasAsync(TipoCategoria? tipo = null, bool soloActivas = true)
    {
        var query = _db.Categorias.AsNoTracking();
        if (soloActivas)
        {
            query = query.Where(c => c.Activo);
        }
        if (tipo.HasValue)
        {
            query = query.Where(c => c.Tipo == tipo.Value || c.Tipo == TipoCategoria.Ambos);
        }
        return await query.OrderBy(c => c.Nombre).ToListAsync();
    }

    public async Task<(bool Exito, string Mensaje, Categoria? Categoria)> CrearCategoriaAsync(
        string nombre, TipoCategoria tipo, string? descripcion = null)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            return (false, "El nombre de la categoría es obligatorio.", null);

        var norm = nombre.Trim();
        var existe = await _db.Categorias.AnyAsync(c => c.Nombre.ToLower() == norm.ToLower());
        if (existe)
            return (false, $"Ya existe una categoría registrada con el nombre '{norm}'.", null);

        var categoria = new Categoria
        {
            Nombre = norm,
            Tipo = tipo,
            Descripcion = descripcion?.Trim(),
            Activo = true
        };

        await _db.Categorias.AddAsync(categoria);
        await _db.SaveChangesAsync();

        return (true, $"Categoría '{norm}' registrada exitosamente.", categoria);
    }

    public async Task<(bool Exito, string Mensaje)> ActivarDesactivarCategoriaAsync(int categoriaId)
    {
        var categoria = await _db.Categorias.FindAsync(categoriaId);
        if (categoria == null)
            return (false, "Categoría no encontrada.");

        categoria.Activo = !categoria.Activo;
        await _db.SaveChangesAsync();

        return (true, categoria.Activo
            ? $"Categoría '{categoria.Nombre}' activada."
            : $"Categoría '{categoria.Nombre}' desactivada.");
    }

    public async Task<IEnumerable<UnidadMedida>> GetUnidadesMedidaAsync()
    {
        return await _db.UnidadesMedida
            .AsNoTracking()
            .OrderBy(u => u.Nombre)
            .ToListAsync();
    }

    public async Task<IEnumerable<Cargo>> GetCargosAsync()
    {
        return await _db.Cargos
            .AsNoTracking()
            .OrderBy(c => c.Nombre)
            .ToListAsync();
    }

    public async Task<(bool Exito, string Mensaje, Cargo? Cargo)> CrearCargoAsync(string nombre, string? descripcion = null)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            return (false, "El nombre del cargo es obligatorio.", null);

        var norm = nombre.Trim();
        var existe = await _db.Cargos.AnyAsync(c => c.Nombre.ToLower() == norm.ToLower());
        if (existe)
            return (false, $"Ya existe un cargo registrado con el nombre '{norm}'.", null);

        var cargo = new Cargo
        {
            Nombre = norm,
            Descripcion = descripcion?.Trim(),
            Activo = true,
            FechaCreacion = DateTime.Now
        };

        await _db.Cargos.AddAsync(cargo);
        await _db.SaveChangesAsync();

        return (true, $"Cargo '{norm}' registrado exitosamente.", cargo);
    }

    public async Task<IEnumerable<Rol>> GetRolesAsync()
    {
        return await _db.Roles
            .AsNoTracking()
            .OrderBy(r => r.RolId)
            .ToListAsync();
    }
}
