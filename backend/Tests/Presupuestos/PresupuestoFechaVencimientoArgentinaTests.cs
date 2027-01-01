using API.Data;
using API.DTO.Request.Presupuestos;
using API.Models;
using API.Services.Auditoria;
using API.Services.Common;
using API.Services.Presupuestos;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Presupuestos;

/// <summary>
/// Los presupuestos usan el dia calendario de Argentina (UTC-3) para el vencimiento:
/// a las 21:00 de Argentina en UTC ya es el dia siguiente, pero el vencimiento y el
/// calculo de "Vencido" deben seguir perteneciendo al mismo dia argentino.
/// </summary>
public class PresupuestoFechaVencimientoArgentinaTests
{
    private sealed class FixedTimeProvider(DateTimeOffset ahoraUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahoraUtc;
    }

    // 2026-12-28 00:30 UTC = 2026-12-27 21:30 en Argentina
    private static readonly DateTimeOffset AhoraDespuesDeLas21 =
        new(2026, 12, 28, 0, 30, 0, TimeSpan.Zero);

    private static async Task<AppDbContext> CrearContextoAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new AppDbContext(options);

        context.Negocios.Add(new Negocio { Id = 1, Nombre = "Cerrajería Don José" });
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
        context.Clientes.Add(new Cliente { Id = 1, Id_negocio = 1, Nombre = "Cliente" });
        context.Productos.Add(new Producto
        {
            Id = 1,
            Id_negocio = 1,
            Nombre = "Cerradura",
            Activo = true,
        });
        await context.SaveChangesAsync();
        return context;
    }

    private static PresupuestoService CrearServicio(AppDbContext context, DateTimeOffset ahoraUtc)
    {
        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.NegocioId).Returns(1);
        currentUser.SetupGet(u => u.UserId).Returns(1);

        var auditoria = new Mock<IAuditoriaService>();
        auditoria.Setup(a => a.RegistrarAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<object?>(),
                It.IsAny<object?>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return new PresupuestoService(
            context,
            currentUser.Object,
            auditoria.Object,
            NullLogger<PresupuestoService>.Instance,
            new FixedTimeProvider(ahoraUtc));
    }

    private static CreatePresupuestoRequest Request(DateTime? fechaVencimiento = null) => new()
    {
        IdCliente = 1,
        FechaVencimiento = fechaVencimiento,
        Detalles = new List<DetallePresupuestoRequest>
        {
            new() { IdProducto = 1, Cantidad = 1, PrecioPactado = 100m },
        },
    };

    [Fact]
    public async Task CreateAsync_DespuesDeLas21Argentina_DefaultDueDateEs30DiasDesdeElDiaArgentino()
    {
        await using var context = await CrearContextoAsync();
        var service = CrearServicio(context, AhoraDespuesDeLas21);

        // 2026-12-27 (Argentina) + 30 días = 2027-01-26
        var result = await service.CreateAsync(Request(), CancellationToken.None);

        Assert.Equal(new DateTime(2027, 1, 26), result.FechaVencimiento.Date);
        Assert.Equal(DateTimeKind.Utc, result.FechaVencimiento.Kind);
    }

    [Fact]
    public async Task CreateAsync_FechaVencimientoExplicita_SeGuardaComoDiaCalendario()
    {
        await using var context = await CrearContextoAsync();
        var service = CrearServicio(context, AhoraDespuesDeLas21);

        var result = await service.CreateAsync(Request(new DateTime(2026, 12, 31)), CancellationToken.None);

        Assert.Equal(new DateTime(2026, 12, 31), result.FechaVencimiento.Date);
        Assert.Equal(DateTimeKind.Utc, result.FechaVencimiento.Kind);
    }

    [Fact]
    public async Task Vencimiento_DespuesDeLas21Argentina_UsaElDiaArgentino()
    {
        await using var context = await CrearContextoAsync();
        context.Presupuestos.AddRange(
            new Presupuesto
            {
                Id = 1,
                Id_negocio = 1,
                IdUsuario = 1,
                IdCliente = 1,
                FechaEmision = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc),
                FechaVencimiento = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc),
                Estado = Enums.EstadoPresupuesto.Pendiente,
                TotalPresupuesto = 100m,
            },
            new Presupuesto
            {
                Id = 2,
                Id_negocio = 1,
                IdUsuario = 1,
                IdCliente = 1,
                FechaEmision = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc),
                FechaVencimiento = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc),
                Estado = Enums.EstadoPresupuesto.Pendiente,
                TotalPresupuesto = 100m,
            });
        await context.SaveChangesAsync();

        var service = CrearServicio(context, AhoraDespuesDeLas21);

        // Vence hoy (27/12 en Argentina): todavía no está vencido a las 21:30.
        var vigente = await service.GetByIdAsync(1, CancellationToken.None);
        Assert.Equal("Pendiente", vigente.Estado);

        // Vence ayer (26/12 en Argentina): ya está vencido.
        var vencido = await service.GetByIdAsync(2, CancellationToken.None);
        Assert.Equal("Vencido", vencido.Estado);

        var listado = await service.GetAllAsync(null, null, CancellationToken.None);
        Assert.Equal("Pendiente", listado.Items.Single(i => i.Id == 1).Estado);
        Assert.Equal("Vencido", listado.Items.Single(i => i.Id == 2).Estado);
    }

    [Fact]
    public void Validator_DespuesDeLas21Argentina_RechazaHoyYAceptaManana()
    {
        var validator = new CreatePresupuestoValidator(new FixedTimeProvider(AhoraDespuesDeLas21));

        // 27/12 es "hoy" en Argentina a las 21:30: no es futura.
        var hoy = validator.Validate(Request(new DateTime(2026, 12, 27)));
        Assert.False(hoy.IsValid);
        Assert.Contains(hoy.Errors, e => e.ErrorMessage == "La fecha de vencimiento debe ser futura.");

        // 28/12 es "mañana" en Argentina: sí es futura.
        var manana = validator.Validate(Request(new DateTime(2026, 12, 28)));
        Assert.True(manana.IsValid);
    }
}
