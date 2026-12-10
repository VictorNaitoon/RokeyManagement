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
/// The sales listing must include the products sold so the admin panel can show
/// them without an extra request per row.
/// </summary>
public class VentasListadoProductosTests
{
    [Fact]
    public async Task ObtenerTodasLasVentasAsync_ShouldIncludeProductNamesInList()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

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
        context.Clientes.Add(new Cliente
        {
            Id = 1,
            Id_negocio = 1,
            Nombre = "Consumidor Final",
        });
        context.Productos.AddRange(
            new Producto { Id = 1, Id_negocio = 1, Nombre = "Cerradura" },
            new Producto { Id = 2, Id_negocio = 1, Nombre = "Llave" },
            new Producto { Id = 3, Id_negocio = 2, Nombre = "Producto Ajeno" });

        context.Ventas.AddRange(
            new Venta
            {
                Id = 1,
                Id_negocio = 1,
                IdUsuario = 1,
                IdCliente = 1,
                FechaVenta = new DateTime(2026, 1, 10, 10, 0, 0, DateTimeKind.Utc),
                TotalVenta = 200m,
            },
            new Venta
            {
                Id = 2,
                Id_negocio = 2,
                IdUsuario = 1,
                IdCliente = 1,
                FechaVenta = new DateTime(2026, 1, 11, 10, 0, 0, DateTimeKind.Utc),
                TotalVenta = 100m,
            });

        context.DetallesVenta.AddRange(
            new DetalleVenta { Id = 1, IdVenta = 1, IdProducto = 1, Cantidad = 1, PrecioUnitario = 150m },
            new DetalleVenta { Id = 2, IdVenta = 1, IdProducto = 2, Cantidad = 2, PrecioUnitario = 25m },
            new DetalleVenta { Id = 3, IdVenta = 2, IdProducto = 3, Cantidad = 1, PrecioUnitario = 100m });
        await context.SaveChangesAsync();

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.NegocioId).Returns(1);

        var service = new VentaService(
            context,
            currentUser.Object,
            Mock.Of<ICajaService>(),
            Mock.Of<IAuditoriaService>(),
            NullLogger<VentaService>.Instance);

        var result = await service.ObtenerTodasLasVentasAsync(1, 20, null, null, CancellationToken.None);

        var venta = Assert.Single(result.Items);
        Assert.Equal(new[] { "Cerradura", "Llave" }, venta.Productos);
    }
}
