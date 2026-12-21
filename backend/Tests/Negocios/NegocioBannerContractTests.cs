using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using API.Data;
using API.DTO.Request.Negocios;
using API.DTO.Response.Negocios;
using API.Models;
using API.Services.Common;
using API.Services.Negocios;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;

namespace API.Tests.Negocios;

/// <summary>
/// Regression cases for the business cover image contract (BannerURL):
/// max length/nullability, authorization, preservation of other fields,
/// JSON shape and alignment of the AddBannerURLToNegocio migration.
/// </summary>
public class NegocioBannerContractTests
{
    private const string Banner = "https://res.cloudinary.com/demo/image/upload/v1/productos/portada.jpg";
    private const string Logo = "https://res.cloudinary.com/demo/image/upload/v1/productos/logo.png";

    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<AppDbContext> SeedAsync()
    {
        var ctx = NewContext();
        ctx.Negocios.Add(new Negocio
        {
            Id = 1,
            Nombre = "Cerrajeria Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Cerrajeria,
            FechaInicioActividades = new DateTime(2024, 1, 1),
        });
        await ctx.SaveChangesAsync();
        return ctx;
    }

    private static Mock<ICurrentUserService> User(bool isAdmin)
    {
        var mock = new Mock<ICurrentUserService>();
        mock.SetupGet(u => u.NegocioId).Returns(1);
        mock.SetupGet(u => u.IsAdmin).Returns(isAdmin);
        return mock;
    }

    [Fact]
    public void BannerURL_Entity_IsNullableString_MaxLength500()
    {
        using var ctx = NewContext();
        var prop = ctx.Model.FindEntityType(typeof(Negocio))!.FindProperty(nameof(Negocio.BannerURL))!;
        Assert.NotNull(prop);
        Assert.Equal(500, prop.GetMaxLength());
        Assert.True(prop.IsNullable);
        Assert.Equal(typeof(string), prop.ClrType);

        var attr = typeof(Negocio).GetProperty(nameof(Negocio.BannerURL))!
            .GetCustomAttributes(typeof(MaxLengthAttribute), true)
            .Cast<MaxLengthAttribute>()
            .Single();
        Assert.Equal(500, attr.Length);
    }

    [Fact]
    public async Task Update_NonAdmin_Throws_AndStoredBannerUnchanged()
    {
        await using var ctx = await SeedAsync();
        var negocio = ctx.Negocios.Single(n => n.Id == 1);
        negocio.BannerURL = Banner;
        await ctx.SaveChangesAsync();
        var service = new NegocioService(ctx, User(false).Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateMiNegocioAsync(
            new ActualizarNegocioRequest
            {
                Nombre = "Hack",
                CUIT = "20-12345678-9",
                Direccion = "Calle 123",
                BannerURL = "https://evil.example/x.jpg",
                Tipo = 0,
            }));

        ctx.ChangeTracker.Clear();
        var stored = ctx.Negocios.Single(n => n.Id == 1);
        Assert.Equal(Banner, stored.BannerURL);
        Assert.Equal("Cerrajeria Test", stored.Nombre);
    }

    [Fact]
    public async Task Update_Banner_PreservesLogoAndOtherFields()
    {
        await using var ctx = await SeedAsync();
        var seed = ctx.Negocios.Single(n => n.Id == 1);
        seed.LogoURL = Logo;
        seed.Telefono = "555";
        seed.Email = "biz@test.com";
        seed.PuntoDeVenta = "PV1";
        seed.CondicionVentas = "Contado";
        await ctx.SaveChangesAsync();
        var service = new NegocioService(ctx, User(true).Object);

        var result = await service.UpdateMiNegocioAsync(new ActualizarNegocioRequest
        {
            Nombre = "Cerrajeria Test",
            CUIT = "20-12345678-9",
            Direccion = "Calle 123",
            LogoURL = Logo,
            BannerURL = Banner,
            Telefono = "555",
            Email = "biz@test.com",
            PuntoDeVenta = "PV1",
            CondicionVentas = "Contado",
            Tipo = 0,
        });

        Assert.NotNull(result);
        Assert.Equal(Banner, result!.BannerURL);
        Assert.Equal(Logo, result.LogoURL);
        Assert.Equal("555", result.Telefono);
        Assert.Equal("biz@test.com", result.Email);
        Assert.Equal("PV1", result.PuntoDeVenta);
        Assert.Equal("Contado", result.CondicionVentas);
    }

    [Fact]
    public void NegocioResponse_Serializes_BannerURL_CamelCase()
    {
        var json = JsonSerializer.Serialize(
            new NegocioResponse
            {
                Nombre = "X",
                CUIT = "1",
                Direccion = "D",
                BannerURL = Banner,
            },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("bannerURL", out var value), json);
        Assert.Equal(Banner, value.GetString());
    }

    [Fact]
    public void ModelSnapshot_IsAlignedWithCurrentModel()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=probe;Username=probe;Password=probe")
            .Options;
        using var ctx = new AppDbContext(options);
        var migrationsAssembly = ctx.GetService<IMigrationsAssembly>();
        Assert.Contains("20261221221547_AddBannerURLToNegocio", migrationsAssembly.Migrations.Keys);

        var modelDiffer = ctx.GetService<IMigrationsModelDiffer>();
        var designTimeModel = ctx.GetService<IDesignTimeModel>().Model;
        var snapshotModel = migrationsAssembly.ModelSnapshot!.Model;
        if (snapshotModel is IMutableModel mutableModel)
        {
            snapshotModel = mutableModel.FinalizeModel();
        }
        snapshotModel = ctx.GetService<IModelRuntimeInitializer>().Initialize(snapshotModel);
        var differences = modelDiffer.GetDifferences(
            snapshotModel.GetRelationalModel(),
            designTimeModel.GetRelationalModel());
        Assert.Empty(differences);
    }

    [Fact]
    public void Migration_AddBannerURL_SqlAddsAndDropsNullableVarchar500()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=probe;Username=probe;Password=probe")
            .Options;
        using var ctx = new AppDbContext(options);
        var migrator = ctx.GetService<IMigrator>();

        var up = migrator.GenerateScript(
            fromMigration: "20261107234401_Add_Anulada_To_Venta",
            toMigration: "20261221221547_AddBannerURLToNegocio");
        Assert.Contains("ALTER TABLE negocio ADD \"BannerURL\" character varying(500);", up);
        Assert.Contains("VALUES ('20261221221547_AddBannerURLToNegocio', '9.0.12')", up);

        var down = migrator.GenerateScript(
            fromMigration: "20261221221547_AddBannerURLToNegocio",
            toMigration: "20261107234401_Add_Anulada_To_Venta");
        Assert.Contains("ALTER TABLE negocio DROP COLUMN \"BannerURL\"", down);
    }
}
