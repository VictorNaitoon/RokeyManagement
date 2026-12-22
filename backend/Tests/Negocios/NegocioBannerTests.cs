using API.Data;
using API.DTO.Request.Negocios;
using API.Models;
using API.Services.Common;
using API.Services.Negocios;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace API.Tests.Negocios;

/// <summary>
/// The business cover image (BannerURL) is stored and returned by the negocio
/// endpoints, while the existing fields keep working as before.
/// </summary>
public class NegocioBannerTests
{
    private const string BannerUrl =
        "https://res.cloudinary.com/demo/image/upload/v1/productos/portada.jpg";
    private const string LogoUrl =
        "https://res.cloudinary.com/demo/image/upload/v1/productos/logo.png";

    private static async Task<(AppDbContext Context, Mock<ICurrentUserService> CurrentUser)> BuildAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new AppDbContext(options);
        context.Negocios.Add(new Negocio
        {
            Id = 1,
            Nombre = "Cerrajería Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Cerrajeria,
            FechaInicioActividades = new DateTime(2024, 1, 1),
        });
        await context.SaveChangesAsync();

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.NegocioId).Returns(1);
        currentUser.SetupGet(u => u.Rol).Returns("Dueño");
        currentUser.SetupGet(u => u.IsAdmin).Returns(true);
        return (context, currentUser);
    }

    [Fact]
    public async Task UpdateMiNegocioAsync_ShouldPersistBannerURL()
    {
        var (context, currentUser) = await BuildAsync();
        await using var _ = context;
        var service = new NegocioService(context, currentUser.Object);

        var result = await service.UpdateMiNegocioAsync(new ActualizarNegocioRequest
        {
            Nombre = "Cerrajería Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            BannerURL = BannerUrl,
            Tipo = 0,
        });

        Assert.NotNull(result);
        Assert.Equal(BannerUrl, result!.BannerURL);
        var stored = await context.Negocios.AsNoTracking().SingleAsync(n => n.Id == 1);
        Assert.Equal(BannerUrl, stored.BannerURL);
    }

    [Fact]
    public async Task GetMiNegocioAsync_ShouldReturnStoredBannerURL()
    {
        var (context, currentUser) = await BuildAsync();
        await using var _ = context;
        context.Negocios.Single(n => n.Id == 1).BannerURL = BannerUrl;
        await context.SaveChangesAsync();
        var service = new NegocioService(context, currentUser.Object);

        var result = await service.GetMiNegocioAsync();

        Assert.NotNull(result);
        Assert.Equal(BannerUrl, result!.BannerURL);
    }

    [Fact]
    public async Task UpdateMiNegocioAsync_ShouldPreserveLogoAndClearBanner_WhenBannerIsNull()
    {
        var (context, currentUser) = await BuildAsync();
        await using var _ = context;
        var negocio = context.Negocios.Single(n => n.Id == 1);
        negocio.LogoURL = LogoUrl;
        negocio.BannerURL = BannerUrl;
        await context.SaveChangesAsync();
        var service = new NegocioService(context, currentUser.Object);

        var result = await service.UpdateMiNegocioAsync(new ActualizarNegocioRequest
        {
            Nombre = "Cerrajería Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            LogoURL = LogoUrl,
            BannerURL = null,
            Tipo = 0,
        });

        Assert.NotNull(result);
        Assert.Equal(LogoUrl, result!.LogoURL);
        Assert.Null(result.BannerURL);
        var stored = await context.Negocios.AsNoTracking().SingleAsync(n => n.Id == 1);
        Assert.Equal(LogoUrl, stored.LogoURL);
        Assert.Null(stored.BannerURL);
    }

    [Fact]
    public void NewNegocio_ShouldDefaultBannerFocusToCenter()
    {
        var negocio = new Negocio
        {
            Nombre = "Cerrajería Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Cerrajeria,
            FechaInicioActividades = new DateTime(2024, 1, 1),
        };

        Assert.Equal(50, negocio.BannerPositionX);
        Assert.Equal(50, negocio.BannerPositionY);
    }

    [Fact]
    public async Task UpdateMiNegocioAsync_ShouldPersistBannerFocusPosition()
    {
        var (context, currentUser) = await BuildAsync();
        await using var _ = context;
        var service = new NegocioService(context, currentUser.Object);

        var result = await service.UpdateMiNegocioAsync(new ActualizarNegocioRequest
        {
            Nombre = "Cerrajería Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            BannerURL = BannerUrl,
            BannerPositionX = 20,
            BannerPositionY = 80,
            Tipo = 0,
        });

        Assert.NotNull(result);
        Assert.Equal(20, result!.BannerPositionX);
        Assert.Equal(80, result.BannerPositionY);
        var stored = await context.Negocios.AsNoTracking().SingleAsync(n => n.Id == 1);
        Assert.Equal(20, stored.BannerPositionX);
        Assert.Equal(80, stored.BannerPositionY);
    }

    [Fact]
    public async Task UpdateMiNegocioAsync_ShouldClampBannerFocusPosition()
    {
        var (context, currentUser) = await BuildAsync();
        await using var _ = context;
        var service = new NegocioService(context, currentUser.Object);

        var result = await service.UpdateMiNegocioAsync(new ActualizarNegocioRequest
        {
            Nombre = "Cerrajería Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            BannerPositionX = 150,
            BannerPositionY = -10,
            Tipo = 0,
        });

        Assert.NotNull(result);
        Assert.Equal(100, result!.BannerPositionX);
        Assert.Equal(0, result.BannerPositionY);
        var stored = await context.Negocios.AsNoTracking().SingleAsync(n => n.Id == 1);
        Assert.Equal(100, stored.BannerPositionX);
        Assert.Equal(0, stored.BannerPositionY);
    }

    [Fact]
    public async Task UpdateMiNegocioAsync_ShouldPreserveBannerFocus_WhenRequestOmitsIt()
    {
        var (context, currentUser) = await BuildAsync();
        await using var _ = context;
        var negocio = context.Negocios.Single(n => n.Id == 1);
        negocio.BannerPositionX = 10;
        negocio.BannerPositionY = 90;
        await context.SaveChangesAsync();
        var service = new NegocioService(context, currentUser.Object);

        var result = await service.UpdateMiNegocioAsync(new ActualizarNegocioRequest
        {
            Nombre = "Cerrajería Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            BannerPositionX = null,
            BannerPositionY = null,
            Tipo = 0,
        });

        Assert.NotNull(result);
        Assert.Equal(10, result!.BannerPositionX);
        Assert.Equal(90, result.BannerPositionY);
        var stored = await context.Negocios.AsNoTracking().SingleAsync(n => n.Id == 1);
        Assert.Equal(10, stored.BannerPositionX);
        Assert.Equal(90, stored.BannerPositionY);
    }
}
