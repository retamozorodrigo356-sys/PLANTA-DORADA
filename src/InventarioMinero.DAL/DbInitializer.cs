using InventarioMinero.DAL.Context;
using InventarioMinero.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace InventarioMinero.DAL;

public static class DbInitializer
{
    public static async Task InitializeAsync(InventarioDbContext context)
    {
        await context.Database.MigrateAsync();

        // 0. Unidades adicionales para lubricantes / líquidos
        var unidadesExtra = new (string Codigo, string Nombre)[]
        {
            ("LT", "Litro"),
            ("GAL", "Galón"),
            ("CIL", "Cilindro")
        };
        foreach (var (cod, nom) in unidadesExtra)
        {
            if (!await context.UnidadesMedida.AnyAsync(u => u.Codigo == cod))
            {
                await context.UnidadesMedida.AddAsync(new UnidadMedida { Codigo = cod, Nombre = nom, Activo = true });
            }
        }
        await context.SaveChangesAsync();

        // 1. Usuarios y Empleados iniciales
        if (!await context.Usuarios.AnyAsync())
        {
            var adminEmpleado = new Empleado
            {
                Codigo = "EMP-001",
                Nombres = "Administrador",
                Apellidos = "Planta Minera",
                DNI = "00000000",
                CargoId = 1, // Jefe de Almacén
                Area = "Almacén Central y Planta",
                FechaIngreso = DateTime.Now.AddYears(-1),
                Activo = true
            };
            await context.Empleados.AddAsync(adminEmpleado);
            await context.SaveChangesAsync();

            var adminUsuario = new Usuario
            {
                EmpleadoId = adminEmpleado.EmpleadoId,
                NombreUsuario = "admin",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("admin123", 11),
                RolId = 1, // Administrador
                Activo = true,
                FechaCreacion = DateTime.Now
            };
            await context.Usuarios.AddAsync(adminUsuario);

            var almaceneroEmpleado = new Empleado
            {
                Codigo = "EMP-002",
                Nombres = "Carlos",
                Apellidos = "Mendoza Roca",
                DNI = "12345678",
                CargoId = 2, // Almacenero
                Area = "Operaciones Mina",
                FechaIngreso = DateTime.Now.AddMonths(-6),
                Activo = true
            };
            await context.Empleados.AddAsync(almaceneroEmpleado);
            await context.SaveChangesAsync();

            var almaceneroUsuario = new Usuario
            {
                EmpleadoId = almaceneroEmpleado.EmpleadoId,
                NombreUsuario = "almacen",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("almacen123", 11),
                RolId = 2, // Almacenero
                Activo = true,
                FechaCreacion = DateTime.Now
            };
            await context.Usuarios.AddAsync(almaceneroUsuario);
            await context.SaveChangesAsync();
        }
    }
}
