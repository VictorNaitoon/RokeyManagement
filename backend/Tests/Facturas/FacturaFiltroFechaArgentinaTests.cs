using API.Data;
using API.Models;
using API.Services.Common;
using API.Services.Facturas;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Facturas;

/// <summary>
/// El filtro fechaDesde/fechaHasta del listado de facturas usa dias calendario de
/// Argentina (UTC-3). A las 21:00 de Argentina en UTC ya es el dia siguiente.
/// </summary>
public class FacturaFiltroFechaArgentinaTests
{
    private static Factura Factura(int id, DateTime fechaUtc) => new()
    {
        Id = id,
        Id_negocio = 1,
        IdVenta = id,
        FechaRealizada = fechaUtc,
        TipoFactura = Enums.TipoComprobante.FacturaC,
        NumeroComprobante = $"F-{id}",
    };

    [Fact]
    public async Task ObtenerTodasLasFacturasAsync_RangoDeUnDiaArgentina_IncluyeFacturasDespuesDeLas21()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

        context.Facturas.AddRange(
            // 2026-12-26 22:00 en Argentina
            Factura(1, new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc)),
            // 2026-12-27 20:30 en Argentina
            Factura(2, new DateTime(2026, 12, 27, 23, 30, 0, DateTimeKind.Utc)),
            // 2026-12-27 21:30 en Argentina (en UTC ya es 2026-12-28)
            Factura(3, new DateTime(2026, 12, 28, 0, 30, 0, DateTimeKind.Utc)),
            // 2026-12-28 00:00 en Argentina
            Factura(4, new DateTime(2026, 12, 28, 3, 0, 0, DateTimeKind.Utc)));
        await context.SaveChangesAsync();

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.NegocioId).Returns(1);
        var service = new FacturaService(context, currentUser.Object, NullLogger<FacturaService>.Instance);

        var result = await service.ObtenerTodasLasFacturasAsync(
            1, 20, new DateTime(2026, 12, 27), new DateTime(2026, 12, 27), CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
        Assert.Equal(new[] { 2, 3 }, result.Items.Select(i => i.Id).OrderBy(id => id));
    }
}
