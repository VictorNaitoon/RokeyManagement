using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using API.Data;
using API.DTO.Request.Negocios;
using API.Models;
using API.Services.Common;
using API.Services.Negocios;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;

namespace API.Tests.Negocios;

public class VerifierBannerFocusProbes
{
    private static async Task<(AppDbContext Context, Mock<ICurrentUserService> User)> BuildAsync(bool isAdmin = true)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new AppDbContext(options);
        context.Negocios.Add(new Negocio
        {
            Id = 1, Nombre = "Cerrajeria Test", CUIT = "20-12345678-9", Direccion = "Calle 123",
            Estado = Enums.EstadoNegocio.Activo, Tipo = Enums.TipoNegocio.Cerrajeria,
            FechaInicioActividades = new DateTime(2024, 1, 1),
        });
        await context.SaveChangesAsync();
        var user = new Mock<ICurrentUserService>();
        user.SetupGet(u => u.NegocioId).Returns(1);
        user.SetupGet(u => u.Rol).Returns(isAdmin ? "Dueno" : "Gerente");
        user.SetupGet(u => u.IsAdmin).Returns(isAdmin);
        return (context, user);
    }

    private static ActualizarNegocioRequest Request(int? x, int? y) => new()
    {
        Nombre = "Cerrajeria Test", CUIT = "20-12345678-9", Direccion = "Calle 123",
        BannerPositionX = x, BannerPositionY = y, Tipo = 0,
    };

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(37, 37)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(int.MaxValue, 100)]
    [InlineData(int.MinValue, 0)]
    public async Task Update_ClampsBothAxes(int input, int expected)
    {
        var (context, user) = await BuildAsync();
        await using var _ = context;
        var service = new NegocioService(context, user.Object);
        var result = await service.UpdateMiNegocioAsync(Request(input, input));
        Assert.Equal(expected, result!.BannerPositionX);
        Assert.Equal(expected, result.BannerPositionY);
        var stored = await context.Negocios.AsNoTracking().SingleAsync(n => n.Id == 1);
        Assert.Equal(expected, stored.BannerPositionX);
        Assert.Equal(expected, stored.BannerPositionY);
    }

    [Fact]
    public async Task Update_ExplicitZero_IsNotTreatedAsOmitted()
    {
        var (context, user) = await BuildAsync();
        await using var _ = context;
        var service = new NegocioService(context, user.Object);
        var result = await service.UpdateMiNegocioAsync(Request(0, 0));
        Assert.Equal(0, result!.BannerPositionX);
        Assert.Equal(0, result.BannerPositionY);
    }

    [Fact]
    public async Task Update_OnlyOneAxis_Omitted_PreservesOtherAxis()
    {
        var (context, user) = await BuildAsync();
        await using var _ = context;
        var negocio = context.Negocios.Single(n => n.Id == 1);
        negocio.BannerPositionX = 11; negocio.BannerPositionY = 88;
        await context.SaveChangesAsync();
        var service = new NegocioService(context, user.Object);
        var result = await service.UpdateMiNegocioAsync(Request(30, null));
        Assert.Equal(30, result!.BannerPositionX);
        Assert.Equal(88, result.BannerPositionY);
    }

    [Fact]
    public async Task Update_ThenGet_ReturnsSavedFocus_AndJsonCamelCaseNumbers()
    {
        var (context, user) = await BuildAsync();
        await using var _ = context;
        var service = new NegocioService(context, user.Object);
        await service.UpdateMiNegocioAsync(Request(23, 77));
        var fetched = await service.GetMiNegocioAsync();
        Assert.Equal(23, fetched!.BannerPositionX);
        Assert.Equal(77, fetched.BannerPositionY);
        var json = JsonSerializer.Serialize(fetched, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(23, doc.RootElement.GetProperty("bannerPositionX").GetInt32());
        Assert.Equal(77, doc.RootElement.GetProperty("bannerPositionY").GetInt32());
    }

    [Fact]
    public async Task Update_NonAdmin_Rejected_AndFocusUnchanged()
    {
        var (context, user) = await BuildAsync(isAdmin: false);
        await using var _ = context;
        var service = new NegocioService(context, user.Object);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateMiNegocioAsync(Request(5, 95)));
        var stored = await context.Negocios.AsNoTracking().SingleAsync(n => n.Id == 1);
        Assert.Equal(50, stored.BannerPositionX);
        Assert.Equal(50, stored.BannerPositionY);
    }

    [Fact]
    public void Model_Columns_AreNonNullableInt_Default50_AndRange0To100()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=probe;Username=probe;Password=probe").Options;
        using var ctx = new AppDbContext(options);
        var entity = ctx.Model.FindEntityType(typeof(Negocio))!;
        foreach (var name in new[] { "BannerPositionX", "BannerPositionY" })
        {
            var prop = entity.FindProperty(name)!;
            Assert.Equal(typeof(int), prop.ClrType);
            Assert.False(prop.IsNullable);
            Assert.Equal(50, prop.GetDefaultValue());
            Assert.Equal("integer", prop.GetColumnType());
        }
        var range = typeof(Negocio).GetProperty("BannerPositionY")!
            .GetCustomAttributes(typeof(RangeAttribute), true).Cast<RangeAttribute>().Single();
        Assert.Equal(0, range.Minimum);
        Assert.Equal(100, range.Maximum);
    }

    [Fact]
    public void Snapshot_IsAligned_AndMigrationRegistered()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=probe;Username=probe;Password=probe").Options;
        using var ctx = new AppDbContext(options);
        var migrationsAssembly = ctx.GetService<IMigrationsAssembly>();
        Assert.Contains("20261222003919_AddBannerPositionToNegocio", migrationsAssembly.Migrations.Keys);
        var differ = ctx.GetService<IMigrationsModelDiffer>();
        var designModel = ctx.GetService<IDesignTimeModel>().Model;
        var snapshotModel = migrationsAssembly.ModelSnapshot!.Model;
        if (snapshotModel is IMutableModel mutable) snapshotModel = mutable.FinalizeModel();
        snapshotModel = ctx.GetService<IModelRuntimeInitializer>().Initialize(snapshotModel);
        Assert.Empty(differ.GetDifferences(snapshotModel.GetRelationalModel(), designModel.GetRelationalModel()));
    }

    [Fact]
    public void Migration_Sql_UpAddsTwoNonNullableDefaults_DownDropsBoth()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=probe;Username=probe;Password=probe").Options;
        using var ctx = new AppDbContext(options);
        var migrator = ctx.GetService<IMigrator>();
        var up = migrator.GenerateScript("20261221221547_AddBannerURLToNegocio", "20261222003919_AddBannerPositionToNegocio");
        var down = migrator.GenerateScript("20261222003919_AddBannerPositionToNegocio", "20261221221547_AddBannerURLToNegocio");
        foreach (var col in new[] { "BannerPositionX", "BannerPositionY" })
        {
            Assert.Contains($"ADD \"{col}\" integer NOT NULL DEFAULT 50", up);
            Assert.Contains($"DROP COLUMN \"{col}\"", down);
        }
        Assert.DoesNotContain("DROP", up);
        Assert.DoesNotContain("ADD", down);
    }
}
