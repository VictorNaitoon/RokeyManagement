using API.Data;
using API.Models;
using API.Services.Auditoria;
using API.Services.Caja;
using API.Services.Common;
using API.Services.Ventas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Ventas;

/// <summary>
/// El filtro fechaDesde/fechaHasta del listado de ventas deben ser dias calendario de
/// Argentina (UTC-3). A las 21:00 de Argentina en UTC ya es el dia siguiente.
/// </summary>
public class VentasFiltroFechaArgentinaTests
{
    private static Venta Venta(int id, DateTime fechaUtc) => new()
    {
        Id = id,
        Id_negocio = 1,
        IdUsuario = 1,
        IdCliente = 1,
        FechaVenta = fechaUtc,
        TotalVenta = 100m,
    };

    private static async Task<AppDbContext> CrearContextoAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new AppDbContext(options);

        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Id_negocio = 1,
            Nombre = "Ana",
            Apellido = "Perez",
            Email = "ana@example.com",
            PasswordHash = "hash",
            Rol = Enums.RolUsuario.Dueño,
        });
        context.Clientes.Add(new Cliente { Id = 1, Id_negocio = 1, Nombre = "Consumidor Final" });
        context.Productos.Add(new Producto { Id = 1, Id_negocio = 1, Nombre = "Cerradura" });

        context.Ventas.AddRange(
            // 2026-12-26 22:00 en Argentina
            Venta(1, new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc)),
            // 2026-12-27 20:30 en Argentina
            Venta(2, new DateTime(2026, 12, 27, 23, 30, 0, DateTimeKind.Utc)),
            // 2026-12-27 21:30 en Argentina (en UTC ya es 2026-12-28)
            Venta(3, new DateTime(2026, 12, 28, 0, 30, 0, DateTimeKind.Utc)),
            // 2026-12-28 00:00 en Argentina
            Venta(4, new DateTime(2026, 12, 28, 3, 0, 0, DateTimeKind.Utc)));

        context.DetallesVenta.AddRange(
            new DetalleVenta { Id = 1, IdVenta = 1, IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m },
            new DetalleVenta { Id = 2, IdVenta = 2, IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m },
            new DetalleVenta { Id = 3, IdVenta = 3, IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m },
            new DetalleVenta { Id = 4, IdVenta = 4, IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m });

        await context.SaveChangesAsync();
        return context;
    }

    private static VentaService CrearServicio(AppDbContext context)
    {
        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.NegocioId).Returns(1);
        return new VentaService(
            context,
            currentUser.Object,
            Mock.Of<ICajaService>(),
            Mock.Of<IAuditoriaService>(),
            NullLogger<VentaService>.Instance);
    }

    [Fact]
    public async Task RangoDeUnDiaArgentina_IncluyeVentasDespuesDeLas21()
    {
        await using var context = await CrearContextoAsync();
        var service = CrearServicio(context);

        var result = await service.ObtenerTodasLasVentasAsync(
            1, 20, new DateTime(2026, 12, 27), new DateTime(2026, 12, 27), CancellationToken.None);

        Assert.Equal(new[] { 2, 3 }, result.Items.Select(i => i.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task FechaHastaArgentina_IncluyeTodoElDiaHastaLas2359()
    {
        await using var context = await CrearContextoAsync();
        var service = CrearServicio(context);

        var result = await service.ObtenerTodasLasVentasAsync(
            1, 20, null, new DateTime(2026, 12, 27), CancellationToken.None);

        Assert.Equal(new[] { 1, 2, 3 }, result.Items.Select(i => i.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task FechaDesdeArgentina_ExcluyeVentasDelDiaAnterior()
    {
        await using var context = await CrearContextoAsync();
        var service = CrearServicio(context);

        var result = await service.ObtenerTodasLasVentasAsync(
            1, 20, new DateTime(2026, 12, 27), null, CancellationToken.None);

        Assert.Equal(new[] { 2, 3, 4 }, result.Items.Select(i => i.Id).OrderBy(id => id));
    }
}
