using API.Data;
using API.DTO.Request.Auditoria;
using API.Services.Auditoria;
using API.Services.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Auditorias;

/// <summary>
/// El filtro de fechas de auditoria debe usar dias calendario de Argentina (UTC-3).
/// A las 21:00 de Argentina en UTC ya es el dia siguiente.
/// </summary>
public class AuditoriaFiltroFechaArgentinaTests
{
    private static API.Models.Auditoria Registro(int id, DateTime fechaUtc) => new()
    {
        Id = id,
        Id_negocio = 1,
        Entidad = "Venta",
        IdRegistro = id,
        IdUsuario = 1,
        Accion = "CREATE",
        Fecha = fechaUtc,
    };

    [Fact]
    public async Task ListarAsync_RangoDeUnDiaArgentina_IncluyeRegistrosDespuesDeLas21()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

        context.Usuarios.Add(new API.Models.Usuario
        {
            Id = 1,
            Id_negocio = 1,
            Nombre = "Ana",
            Apellido = "Perez",
            Email = "ana@example.com",
            PasswordHash = "hash",
            Rol = API.Models.Enums.RolUsuario.Dueño,
        });
        context.Auditorias.AddRange(
            // 2026-12-26 22:00 en Argentina
            Registro(1, new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc)),
            // 2026-12-27 20:30 en Argentina
            Registro(2, new DateTime(2026, 12, 27, 23, 30, 0, DateTimeKind.Utc)),
            // 2026-12-27 21:30 en Argentina (en UTC ya es 2026-12-28)
            Registro(3, new DateTime(2026, 12, 28, 0, 30, 0, DateTimeKind.Utc)),
            // 2026-12-28 00:00 en Argentina
            Registro(4, new DateTime(2026, 12, 28, 3, 0, 0, DateTimeKind.Utc)));
        await context.SaveChangesAsync();

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.NegocioId).Returns(1);
        var service = new AuditoriaService(context, currentUser.Object, NullLogger<AuditoriaService>.Instance);

        var (items, total) = await service.ListarAsync(new FiltroAuditoriaRequest
        {
            FechaDesde = new DateTime(2026, 12, 27),
            FechaHasta = new DateTime(2026, 12, 27),
        }, CancellationToken.None);

        Assert.Equal(2, total);
        Assert.Equal(new[] { 2, 3 }, items.Select(i => i.Id).OrderBy(id => id));
    }
}
