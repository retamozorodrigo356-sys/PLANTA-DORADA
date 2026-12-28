using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventarioMinero.BLL.Services.Interfaces;
using InventarioMinero.Models.Entities;
using InventarioMinero.Models.Enums;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Windows;

namespace InventarioMinero.WPF.ViewModels;

public partial class EPPViewModel : ObservableObject
{
    private readonly IServiceScopeFactory _scopeFactory;

    public ObservableCollection<EPP> EPPList { get; } = new();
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
        _ = CargarEPPAsync();
    }

    [ObservableProperty]
    private bool _soloBajoStock;

    partial void OnSoloBajoStockChanged(bool value)
    {
        _ = CargarEPPAsync();
    }

    // Estado UI
    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private EPP? _eppSeleccionado;

    [ObservableProperty]
    private bool _isFormOpen;

    [ObservableProperty]
    private bool _isEditMode;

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
    private string? _formTalla;

    [ObservableProperty]
    private int? _formVidaUtilMeses = 6;

    [ObservableProperty]
    private int _formCategoriaId;

    [ObservableProperty]
    private int _formUnidadId;

    [ObservableProperty]
    private decimal _formStockMinimo = 10;

    [ObservableProperty]
    private decimal? _formStockMaximo;

    [ObservableProperty]
    private decimal _formStockActual = 0;

    [ObservableProperty]
    private string _formPrecioUnitario = string.Empty;

    [ObservableProperty]
    private bool _formActivo = true;

    // KPIs en tiempo real
    [ObservableProperty]
    private int _totalEPPs;

    [ObservableProperty]
    private decimal _totalStockUnidades;

    [ObservableProperty]
    private int _alertasStockBajo;

    public EPPViewModel(IServiceScopeFactory scopeFactory)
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
            await CargarEPPAsync();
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

            var cats = await catalogoService.GetCategoriasAsync(TipoCategoria.EPP, soloActivas: true);
            Categorias.Clear();
            foreach (var c in cats) Categorias.Add(c);

            var catsTodas = await catalogoService.GetCategoriasAsync(TipoCategoria.EPP, soloActivas: false);
            CategoriasGestion.Clear();
            foreach (var c in catsTodas) CategoriasGestion.Add(c);

            var unidadesEppPermitidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "UND", "PAR", "JGO", "CJA"
            };
            var unds = (await catalogoService.GetUnidadesMedidaAsync())
                .Where(u => unidadesEppPermitidas.Contains(u.Codigo));
            Unidades.Clear();
            foreach (var u in unds) Unidades.Add(u);
        }
        catch (Exception ex)
        {
            MostrarFeedback($"Error al cargar catálogos: {ex.Message}", false);
        }
    }

    [RelayCommand]
    public async Task CargarEPPAsync()
    {
        try
        {
            IsLoading = true;

            using var scope = _scopeFactory.CreateScope();
            var eppService = scope.ServiceProvider.GetRequiredService<IEPPService>();

            // Métricas globales del catálogo completo
            var todos = (await eppService.GetTodosAsync()).ToList();
            TotalEPPs = todos.Count;
            TotalStockUnidades = todos.Sum(e => e.StockActual);
            AlertasStockBajo = todos.Count(e => e.StockActual <= e.StockMinimo);

            int? catId = CategoriaFiltro?.CategoriaId;
            var list = await eppService.BuscarAvanzadoAsync(Busqueda, catId, SoloBajoStock);

            EPPList.Clear();
            foreach (var e in list)
            {
                EPPList.Add(e);
            }
        }
        catch (Exception ex)
        {
            MostrarFeedback($"Error al consultar EPP: {ex.Message}", false);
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
        await CargarEPPAsync();
    }

    [RelayCommand]
    private async Task AbrirNuevoAsync()
    {
        IsEditMode = false;
        FormId = 0;
        using (var scope = _scopeFactory.CreateScope())
        {
            var eppService = scope.ServiceProvider.GetRequiredService<IEPPService>();
            FormCodigo = await eppService.GenerarCodigoAsync();
        }
        FormNombre = string.Empty;
        FormDescripcion = string.Empty;
        FormMarca = string.Empty;
        FormTalla = string.Empty;
        FormVidaUtilMeses = 6;
        FormStockMinimo = 10;
        FormStockMaximo = 100;
        FormStockActual = 20;
        FormPrecioUnitario = string.Empty;
        FormActivo = true;

        if (Categorias.Any()) FormCategoriaId = Categorias.First().CategoriaId;
        if (Unidades.Any()) FormUnidadId = Unidades.First().UnidadId;

        IsFormOpen = true;
    }

    [RelayCommand]
    private void AbrirEditar(EPP? epp)
    {
        var target = epp ?? EppSeleccionado;
        if (target == null) return;

        IsEditMode = true;
        FormId = target.EPPId;
        FormCodigo = target.Codigo;
        FormNombre = target.Nombre;
        FormDescripcion = target.Descripcion;
        FormMarca = target.Marca;
        FormTalla = target.Talla;
        FormVidaUtilMeses = target.VidaUtilMeses;
        FormCategoriaId = target.CategoriaId;
        FormUnidadId = target.UnidadId;
        FormStockMinimo = target.StockMinimo;
        FormStockMaximo = target.StockMaximo;
        FormStockActual = target.StockActual;
        FormPrecioUnitario = target.PrecioUnitario > 0 ? target.PrecioUnitario.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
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
                NuevaCategoriaNombre, TipoCategoria.EPP, NuevaCategoriaDescripcion);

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
            MostrarFeedback("El nombre del equipo EPP es requerido.", false);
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
            var eppService = scope.ServiceProvider.GetRequiredService<IEPPService>();

            if (IsEditMode)
            {
                var e = new EPP
                {
                    EPPId = FormId,
                    Codigo = FormCodigo,
                    Nombre = FormNombre.Trim(),
                    Descripcion = FormDescripcion?.Trim(),
                    Marca = FormMarca?.Trim(),
                    Talla = FormTalla?.Trim(),
                    VidaUtilMeses = FormVidaUtilMeses,
                    CategoriaId = FormCategoriaId,
                    UnidadId = FormUnidadId,
                    StockMinimo = FormStockMinimo,
                    StockMaximo = FormStockMaximo,
                    StockActual = FormStockActual,
                    PrecioUnitario = precioUnitario,
                    Activo = FormActivo
                };

                var (exito, mensaje) = await eppService.ActualizarAsync(e);
                if (exito)
                {
                    MostrarFeedback("Equipo EPP actualizado con éxito.", true);
                    IsFormOpen = false;
                    await CargarEPPAsync();
                }
                else
                {
                    MostrarFeedback(mensaje, false);
                }
            }
            else
            {
                var e = new EPP
                {
                    Codigo = FormCodigo.Trim(),
                    Nombre = FormNombre.Trim(),
                    Descripcion = FormDescripcion?.Trim(),
                    Marca = FormMarca?.Trim(),
                    Talla = FormTalla?.Trim(),
                    VidaUtilMeses = FormVidaUtilMeses,
                    CategoriaId = FormCategoriaId,
                    UnidadId = FormUnidadId,
                    StockMinimo = FormStockMinimo,
                    StockMaximo = FormStockMaximo,
                    StockActual = FormStockActual,
                    PrecioUnitario = precioUnitario,
                    Activo = FormActivo
                };

                var (exito, mensaje, nuevo) = await eppService.CrearAsync(e);
                if (exito)
                {
                    MostrarFeedback("Equipo EPP registrado exitosamente en almacén.", true);
                    IsFormOpen = false;
                    await CargarEPPAsync();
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
    private async Task CambiarEstadoAsync(EPP? epp)
    {
        var target = epp ?? EppSeleccionado;
        if (target == null) return;

        var accion = target.Activo ? "desactivar" : "activar";
        var res = MessageBox.Show(
            $"¿Está seguro de que desea {accion} el equipo '{target.Nombre}' ({target.Codigo})?",
            "Confirmación",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Yes)
        {
            using var scope = _scopeFactory.CreateScope();
            var eppService = scope.ServiceProvider.GetRequiredService<IEPPService>();
            var (exito, mensaje) = await eppService.ActivarDesactivarAsync(target.EPPId);
            await CargarEPPAsync();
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
