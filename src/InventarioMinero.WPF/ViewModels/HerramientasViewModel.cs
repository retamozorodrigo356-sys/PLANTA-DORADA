using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.Models.Entities;
using InventarioMinero.Models.Enums;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Windows;

namespace InventarioMinero.WPF.ViewModels;

public partial class HerramientasViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopeFactory;

    public ObservableCollection<Herramienta> Herramientas { get; } = new();
    public ObservableCollection<Categoria> Categorias { get; } = new();
    public ObservableCollection<Categoria> CategoriasGestion { get; } = new();
    public ObservableCollection<UnidadMedida> Unidades { get; } = new();

    // Filtros
    [ObservableProperty]
    private string _busqueda = string.Empty;

    [ObservableProperty]
    private Categoria? _categoriaFiltro;

    partial void OnCategoriaFiltroChanged(Categoria? value)
    {
        _ = CargarHerramientasAsync();
    }

    [ObservableProperty]
    private bool _soloBajoStock;

    partial void OnSoloBajoStockChanged(bool value)
    {
        _ = CargarHerramientasAsync();
    }

    // Estado UI
    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private Herramienta? _herramientaSeleccionada;

    [ObservableProperty]
    private bool _isFormOpen;

    [ObservableProperty]
    private bool _isEditMode;

    [ObservableProperty]
    private bool _isCreateMode = true;

    // Modal Nueva Categoría
    [ObservableProperty]
    private bool _mostrarModalCategoria;

    [ObservableProperty]
    private string _nuevaCategoriaNombre = string.Empty;

    [ObservableProperty]
    private string? _nuevaCategoriaDescripcion;

    [ObservableProperty]
    private string? _mensajeFeedback;

    [ObservableProperty]
    private bool _isFeedbackSuccess;

    // Campos del Formulario
    [ObservableProperty]
    private int _formId;

    [ObservableProperty]
    private string _formCodigo = string.Empty;

    [ObservableProperty]
    private string _formNombre = string.Empty;

    [ObservableProperty]
    private string? _formDescripcion;

    [ObservableProperty]
    private string? _formMarca;

    [ObservableProperty]
    private string? _formModelo;

    [ObservableProperty]
    private int _formCategoriaId;

    [ObservableProperty]
    private int _formUnidadId;

    [ObservableProperty]
    private decimal _formStockMinimo = 2;

    [ObservableProperty]
    private decimal? _formStockMaximo;

    [ObservableProperty]
    private string _formPrecioUnitario = string.Empty;

    [ObservableProperty]
    private decimal _formStockInicial = 0;

    [ObservableProperty]
    private bool _formActivo = true;

    // KPIs en tiempo real
    [ObservableProperty]
    private int _totalHerramientas;

    [ObservableProperty]
    private decimal _totalStockUnidades;

    [ObservableProperty]
    private int _alertasStockBajo;

    public HerramientasViewModel(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    private readonly SemaphoreSlim _initLock = new(1, 1);

    [RelayCommand]
    public async Task InicializarAsync()
    {
        if (!await _initLock.WaitAsync(0)) return;
        try
        {
            MensajeFeedback = null;
            await CargarCatalogosAsync();
            await CargarHerramientasAsync();
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task CargarCatalogosAsync()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var catalogoService = scope.ServiceProvider.GetRequiredService<ICatalogoService>();

            var cats = await catalogoService.GetCategoriasAsync(TipoCategoria.Herramienta, soloActivas: true);
            Categorias.Clear();
            foreach (var c in cats) Categorias.Add(c);

            var catsTodas = await catalogoService.GetCategoriasAsync(TipoCategoria.Herramienta, soloActivas: false);
            CategoriasGestion.Clear();
            foreach (var c in catsTodas) CategoriasGestion.Add(c);

            var unds = await catalogoService.GetUnidadesMedidaAsync();
            Unidades.Clear();
            foreach (var u in unds) Unidades.Add(u);
        }
        catch (Exception ex)
        {
            MostrarFeedback($"Error al cargar catálogos: {ex.Message}", false);
        }
    }

    [RelayCommand]
    public async Task CargarHerramientasAsync()
    {
        try
        {
            IsLoading = true;

            using var scope = _scopeFactory.CreateScope();
            var herramientaService = scope.ServiceProvider.GetRequiredService<IHerramientaService>();

            // Métricas globales del catálogo completo
            var todas = (await herramientaService.GetTodasAsync()).ToList();
            TotalHerramientas = todas.Count;
            TotalStockUnidades = todas.Sum(h => h.Stock?.CantidadActual ?? 0);
            AlertasStockBajo = todas.Count(h => h.Stock != null && (h.Stock.CantidadActual - h.Stock.CantidadReservada) <= h.StockMinimo);

            int? catId = CategoriaFiltro?.CategoriaId;
            var list = await herramientaService.BuscarAvanzadoAsync(Busqueda, catId, SoloBajoStock);

            Herramientas.Clear();
            foreach (var h in list)
            {
                Herramientas.Add(h);
            }
        }
        catch (Exception ex)
        {
            MostrarFeedback($"Error al consultar herramientas: {ex.Message}", false);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task LimpiarFiltrosAsync()
    {
        Busqueda = string.Empty;
        CategoriaFiltro = null;
        SoloBajoStock = false;
        await CargarHerramientasAsync();
    }

    [RelayCommand]
    private async Task AbrirNuevoAsync()
    {
        IsEditMode = false;
        IsCreateMode = true;
        FormId = 0;
        using (var scope = _scopeFactory.CreateScope())
        {
            var herramientaService = scope.ServiceProvider.GetRequiredService<IHerramientaService>();
            FormCodigo = await herramientaService.GenerarCodigoAsync();
        }
        FormNombre = string.Empty;
        FormDescripcion = string.Empty;
        FormMarca = string.Empty;
        FormModelo = string.Empty;
        FormStockMinimo = 3;
        FormStockMaximo = 50;
        FormPrecioUnitario = string.Empty;
        FormStockInicial = 1;
        FormActivo = true;

        if (Categorias.Any()) FormCategoriaId = Categorias.First().CategoriaId;
        if (Unidades.Any()) FormUnidadId = Unidades.First().UnidadId;

        IsFormOpen = true;
    }

    [RelayCommand]
    private void AbrirEditar(Herramienta? herramienta)
    {
        var target = herramienta ?? HerramientaSeleccionada;
        if (target == null) return;

        IsEditMode = true;
        IsCreateMode = false;
        FormId = target.HerramientaId;
        FormCodigo = target.Codigo;
        FormNombre = target.Nombre;
        FormDescripcion = target.Descripcion;
        FormMarca = target.Marca;
        FormModelo = target.Modelo;
        FormCategoriaId = target.CategoriaId;
        FormUnidadId = target.UnidadId;
        FormStockMinimo = target.StockMinimo;
        FormStockMaximo = target.StockMaximo;
        FormPrecioUnitario = target.PrecioUnitario > 0 ? target.PrecioUnitario.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        FormStockInicial = target.Stock?.CantidadActual ?? 0;
        FormActivo = target.Activo;

        IsFormOpen = true;
    }

    [RelayCommand]
    private void CancelarForm()
    {
        IsFormOpen = false;
    }

    [RelayCommand]
    private async Task AbrirModalCategoriaAsync()
    {
        NuevaCategoriaNombre = string.Empty;
        NuevaCategoriaDescripcion = string.Empty;
        await CargarCatalogosAsync();
        MostrarModalCategoria = true;
    }

    [RelayCommand]
    private void CerrarModalCategoria()
    {
        MostrarModalCategoria = false;
    }

    [RelayCommand]
    private async Task AlternarEstadoCategoriaAsync(Categoria? categoria)
    {
        if (categoria == null) return;

        try
        {
            IsLoading = true;
            using var scope = _scopeFactory.CreateScope();
            var catalogoService = scope.ServiceProvider.GetRequiredService<ICatalogoService>();
            var (exito, mensaje) = await catalogoService.ActivarDesactivarCategoriaAsync(categoria.CategoriaId);

            MostrarFeedback(mensaje, exito);
            if (exito)
            {
                if (CategoriaFiltro?.CategoriaId == categoria.CategoriaId)
                    CategoriaFiltro = null;

                await CargarCatalogosAsync();
            }
        }
        catch (Exception ex)
        {
            MostrarFeedback($"Error al actualizar categoría: {ex.Message}", false);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task GuardarCategoriaAsync()
    {
        if (string.IsNullOrWhiteSpace(NuevaCategoriaNombre))
        {
            MostrarFeedback("Debe ingresar el nombre de la categoría.", false);
            return;
        }

        try
        {
            IsLoading = true;
            using var scope = _scopeFactory.CreateScope();
            var catalogoService = scope.ServiceProvider.GetRequiredService<ICatalogoService>();
            var (exito, mensaje, nuevaCat) = await catalogoService.CrearCategoriaAsync(
                NuevaCategoriaNombre, TipoCategoria.Herramienta, NuevaCategoriaDescripcion);

            MostrarFeedback(mensaje, exito);
            if (exito)
            {
                MostrarModalCategoria = false;
                await CargarCatalogosAsync();
                if (IsFormOpen && nuevaCat != null)
                {
                    FormCategoriaId = nuevaCat.CategoriaId;
                }
            }
        }
        catch (Exception ex)
        {
            MostrarFeedback($"Error al guardar categoría: {ex.Message}", false);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task GuardarAsync()
    {
        if (string.IsNullOrWhiteSpace(FormNombre))
        {
            MostrarFeedback("El nombre de la herramienta es requerido.", false);
            return;
        }

        if (FormCategoriaId <= 0)
        {
            MostrarFeedback("Seleccione una categoría válida.", false);
            return;
        }

        if (FormUnidadId <= 0)
        {
            MostrarFeedback("Seleccione una unidad de medida.", false);
            return;
        }

        decimal precioUnitario = 0m;
        if (!string.IsNullOrWhiteSpace(FormPrecioUnitario))
        {
            var textoPrecio = FormPrecioUnitario.Trim().Replace(',', '.');
            if (!decimal.TryParse(textoPrecio, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out precioUnitario) || precioUnitario < 0)
            {
                MostrarFeedback("Ingrese un precio referencial válido (o déjelo vacío).", false);
                return;
            }
        }

        try
        {
            IsLoading = true;
            using var scope = _scopeFactory.CreateScope();
            var herramientaService = scope.ServiceProvider.GetRequiredService<IHerramientaService>();

            if (IsEditMode)
            {
                var h = new Herramienta
                {
                    HerramientaId = FormId,
                    Codigo = FormCodigo,
                    Nombre = FormNombre.Trim(),
                    Descripcion = FormDescripcion?.Trim(),
                    Marca = FormMarca?.Trim(),
                    Modelo = FormModelo?.Trim(),
                    CategoriaId = FormCategoriaId,
                    UnidadId = FormUnidadId,
                    StockMinimo = FormStockMinimo,
                    StockMaximo = FormStockMaximo,
                    PrecioUnitario = precioUnitario,
                    Activo = FormActivo
                };

                var (exito, mensaje) = await herramientaService.ActualizarAsync(h);
                if (exito)
                {
                    MostrarFeedback("Herramienta actualizada con éxito.", true);
                    IsFormOpen = false;
                    await CargarHerramientasAsync();
                }
                else
                {
                    MostrarFeedback(mensaje, false);
                }
            }
            else
            {
                var h = new Herramienta
                {
                    Codigo = FormCodigo.Trim(),
                    Nombre = FormNombre.Trim(),
                    Descripcion = FormDescripcion?.Trim(),
                    Marca = FormMarca?.Trim(),
                    Modelo = FormModelo?.Trim(),
                    CategoriaId = FormCategoriaId,
                    UnidadId = FormUnidadId,
                    StockMinimo = FormStockMinimo,
                    StockMaximo = FormStockMaximo,
                    PrecioUnitario = precioUnitario,
                    Activo = FormActivo
                };

                var (exito, mensaje, nueva) = await herramientaService.CrearConStockInicialAsync(h, FormStockInicial);
                if (exito)
                {
                    MostrarFeedback("Herramienta y stock inicial registrados con éxito.", true);
                    IsFormOpen = false;
                    await CargarHerramientasAsync();
                }
                else
                {
                    MostrarFeedback(mensaje, false);
                }
            }
        }
        catch (Exception ex)
        {
            MostrarFeedback($"Error al guardar: {ex.Message}", false);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task CambiarEstadoAsync(Herramienta? herramienta)
    {
        var target = herramienta ?? HerramientaSeleccionada;
        if (target == null) return;

        var accion = target.Activo ? "desactivar" : "activar";
        var res = MessageBox.Show(
            $"¿Está seguro de que desea {accion} la herramienta '{target.Nombre}' ({target.Codigo})?",
            "Confirmación",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Yes)
        {
            using var scope = _scopeFactory.CreateScope();
            var herramientaService = scope.ServiceProvider.GetRequiredService<IHerramientaService>();
            var (exito, mensaje) = await herramientaService.ActivarDesactivarAsync(target.HerramientaId);
            await CargarHerramientasAsync();
            MostrarFeedback(mensaje, exito);
        }
    }

    private void MostrarFeedback(string mensaje, bool esExito)
    {
        MensajeFeedback = mensaje;
        IsFeedbackSuccess = esExito;

        _ = Task.Run(async () =>
        {
            await Task.Delay(4000);
            Application.Current?.Dispatcher?.Invoke(() =>
            {
                if (MensajeFeedback == mensaje)
                {
                    MensajeFeedback = null;
                }
            });
        });
    }
}
