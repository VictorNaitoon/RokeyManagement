using System.Security.Cryptography;
using System.Text;
using API.Data;
using API.DTO.Request.Usuarios;
using API.Models;
using API.Services;
using API.Services.Auditoria;
using API.Services.Auth;
using API.Services.Common;
using API.Services.SuperAdmin;
using API.Services.Usuarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;

namespace API.Tests.Auth;

public class PasswordHashingTests
{
    private const string LegacyPassword = "Legacy-Pass-123!";
    private const string NewPassword = "New-Pass-456!";

    private static AppDbContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static string HashLegacySha256(string password)
    {
        using var sha256 = SHA256.Create();
        return Convert.ToBase64String(sha256.ComputeHash(Encoding.UTF8.GetBytes(password)));
    }

    private static bool IsLegacySha256Format(string hash) =>
        hash.Length == 44 &&
        Convert.TryFromBase64String(hash, new byte[32], out var written) &&
        written == 32;

    [Fact]
    public void HashPassword_ShouldUseSaltedNewFormat()
    {
        var first = AuthService.HashPassword(NewPassword);
        var second = AuthService.HashPassword(NewPassword);

        Assert.NotEqual(first, second);
        Assert.False(IsLegacySha256Format(first));
        Assert.True(AuthService.VerifyPassword(NewPassword, first));
        Assert.False(AuthService.VerifyPassword("wrong-password", first));
    }

    [Fact]
    public void VerifyPassword_ShouldAcceptLegacySha256Hash()
    {
        var legacyHash = HashLegacySha256(LegacyPassword);

        Assert.True(IsLegacySha256Format(legacyHash));
        Assert.True(AuthService.VerifyPassword(LegacyPassword, legacyHash));
        Assert.False(AuthService.VerifyPassword("wrong-password", legacyHash));
    }

    [Fact]
    public void VerifyPassword_ShouldRejectMalformedHashes()
    {
        Assert.False(AuthService.VerifyPassword("123123", "123123"));
        Assert.False(AuthService.VerifyPassword(LegacyPassword, string.Empty));
        Assert.False(AuthService.VerifyPassword(LegacyPassword, "not-base64!!"));
        Assert.False(AuthService.VerifyPassword(LegacyPassword, HashLegacySha256("other-password")));
    }

    [Fact]
    public async Task AuthenticateAsync_WithLegacyHash_ShouldRehashAndPersist()
    {
        using var context = CreateInMemoryContext();
        var legacyHash = HashLegacySha256(LegacyPassword);

        context.Negocios.Add(new Negocio
        {
            Id = 10,
            Nombre = "Test",
            CUIT = "20-12345678-9",
            Estado = Enums.EstadoNegocio.Activo
        });
        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Id_negocio = 10,
            Email = "user@test.com",
            PasswordHash = legacyHash,
            Nombre = "Test",
            Apellido = "User",
            Rol = Enums.RolUsuario.Dueño,
            Activo = true
        });
        await context.SaveChangesAsync();

        var authService = new AuthService(context);

        var (usuario, error) = await authService.AuthenticateAsync("user@test.com", LegacyPassword);

        Assert.Null(error);
        Assert.NotNull(usuario);
        var storedHash = context.Usuarios.AsNoTracking().Single(u => u.Id == 1).PasswordHash;
        Assert.NotEqual(legacyHash, storedHash);
        Assert.False(IsLegacySha256Format(storedHash));
        Assert.True(AuthService.VerifyPassword(LegacyPassword, storedHash));
    }

    [Fact]
    public async Task AuthenticateAsync_WithNewHash_ShouldNotRewriteHash()
    {
        using var context = CreateInMemoryContext();
        var newHash = AuthService.HashPassword(LegacyPassword);

        context.Negocios.Add(new Negocio
        {
            Id = 10,
            Nombre = "Test",
            CUIT = "20-12345678-9",
            Estado = Enums.EstadoNegocio.Activo
        });
        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Id_negocio = 10,
            Email = "user@test.com",
            PasswordHash = newHash,
            Nombre = "Test",
            Apellido = "User",
            Rol = Enums.RolUsuario.Dueño,
            Activo = true
        });
        await context.SaveChangesAsync();

        var authService = new AuthService(context);

        var (usuario, error) = await authService.AuthenticateAsync("user@test.com", LegacyPassword);

        Assert.Null(error);
        Assert.NotNull(usuario);
        var storedHash = context.Usuarios.AsNoTracking().Single(u => u.Id == 1).PasswordHash;
        Assert.Equal(newHash, storedHash);
    }

    [Fact]
    public async Task AuthenticateAsync_WithLegacyHashAndWrongPassword_ShouldNotRehash()
    {
        using var context = CreateInMemoryContext();
        var legacyHash = HashLegacySha256(LegacyPassword);

        context.Negocios.Add(new Negocio
        {
            Id = 10,
            Nombre = "Test",
            CUIT = "20-12345678-9",
            Estado = Enums.EstadoNegocio.Activo
        });
        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Id_negocio = 10,
            Email = "user@test.com",
            PasswordHash = legacyHash,
            Nombre = "Test",
            Apellido = "User",
            Rol = Enums.RolUsuario.Dueño,
            Activo = true
        });
        await context.SaveChangesAsync();

        var authService = new AuthService(context);

        var (usuario, error) = await authService.AuthenticateAsync("user@test.com", "wrong-password");

        Assert.Null(usuario);
        Assert.Equal("Contraseña incorrecta", error);
        var storedHash = context.Usuarios.AsNoTracking().Single(u => u.Id == 1).PasswordHash;
        Assert.Equal(legacyHash, storedHash);
    }

    [Fact]
    public async Task AuthenticateSuperAdminAsync_WithLegacyHash_ShouldRehashAndPersist()
    {
        using var context = CreateInMemoryContext();
        var legacyHash = HashLegacySha256(LegacyPassword);

        context.SuperAdmins.Add(new SuperAdmin
        {
            Id = 1,
            Email = "super@test.com",
            PasswordHash = legacyHash,
            Rol = "SuperAdmin",
            Activo = true
        });
        await context.SaveChangesAsync();

        var authService = new AuthService(context);

        var (superAdmin, error) = await authService.AuthenticateSuperAdminAsync("super@test.com", LegacyPassword);

        Assert.Null(error);
        Assert.NotNull(superAdmin);
        var storedHash = context.SuperAdmins.AsNoTracking().Single(s => s.Id == 1).PasswordHash;
        Assert.NotEqual(legacyHash, storedHash);
        Assert.False(IsLegacySha256Format(storedHash));
        Assert.True(AuthService.VerifyPassword(LegacyPassword, storedHash));
    }

    [Fact]
    public async Task RegisterAsync_ShouldStoreNewFormatHash()
    {
        using var context = CreateInMemoryContext();
        var authService = new AuthService(context);

        var (usuario, error) = await authService.RegisterAsync(
            "new@test.com",
            NewPassword,
            "New",
            "User",
            10,
            Enums.RolUsuario.Dueño);

        Assert.Null(error);
        Assert.NotNull(usuario);
        var storedHash = context.Usuarios.AsNoTracking().Single(u => u.Email == "new@test.com").PasswordHash;
        Assert.False(IsLegacySha256Format(storedHash));
        Assert.True(AuthService.VerifyPassword(NewPassword, storedHash));
    }

    [Fact]
    public async Task CambiarPasswordAsync_WithLegacyCurrentPassword_ShouldStoreNewHash()
    {
        using var context = CreateInMemoryContext();
        var legacyHash = HashLegacySha256(LegacyPassword);

        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Id_negocio = 10,
            Email = "user@test.com",
            PasswordHash = legacyHash,
            Nombre = "Test",
            Apellido = "User",
            Rol = Enums.RolUsuario.Dueño,
            Activo = true
        });
        await context.SaveChangesAsync();

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(x => x.UserId).Returns(1);
        currentUser.SetupGet(x => x.NegocioId).Returns(10);
        currentUser.SetupGet(x => x.Rol).Returns("Dueño");

        var authServiceMock = new Mock<IAuthService>();
        authServiceMock
            .Setup(x => x.RevokeAllUserTokensAsync(1))
            .ReturnsAsync(1);

        var service = new UsuarioService(
            context,
            currentUser.Object,
            Mock.Of<IAuditoriaService>(),
            authServiceMock.Object);

        var changed = await service.CambiarPasswordAsync(new CambiarPasswordRequest
        {
            PasswordActual = LegacyPassword,
            PasswordNuevo = NewPassword
        });

        Assert.True(changed);
        var storedHash = context.Usuarios.AsNoTracking().Single(u => u.Id == 1).PasswordHash;
        Assert.NotEqual(legacyHash, storedHash);
        Assert.False(IsLegacySha256Format(storedHash));
        Assert.True(AuthService.VerifyPassword(NewPassword, storedHash));
        Assert.False(AuthService.VerifyPassword(LegacyPassword, storedHash));
        authServiceMock.Verify(x => x.RevokeAllUserTokensAsync(1), Times.Once);
    }

    [Fact]
    public async Task UsuarioServiceCreateAsync_ShouldStoreNewFormatHash()
    {
        using var context = CreateInMemoryContext();
        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(x => x.UserId).Returns(1);
        currentUser.SetupGet(x => x.NegocioId).Returns(10);
        currentUser.SetupGet(x => x.Rol).Returns("Dueño");

        var service = new UsuarioService(
            context,
            currentUser.Object,
            Mock.Of<IAuditoriaService>(),
            Mock.Of<IAuthService>());

        var created = await service.CreateAsync(new CrearUsuarioRequest
        {
            Email = "created@test.com",
            Password = NewPassword,
            Nombre = "Created",
            Apellido = "User",
            Rol = (int)Enums.RolUsuario.Empleado
        });

        Assert.Equal("created@test.com", created.Email);
        var storedHash = context.Usuarios.AsNoTracking().Single(u => u.Email == "created@test.com").PasswordHash;
        Assert.False(IsLegacySha256Format(storedHash));
        Assert.True(AuthService.VerifyPassword(NewPassword, storedHash));
    }

    [Fact]
    public async Task SuperAdminServiceCreateTenantAsync_ShouldStoreNewFormatHash()
    {
        using var context = CreateInMemoryContext();
        context.Planes.Add(new Plan
        {
            Id = 1,
            Nombre = "Test Plan",
            PrecioMensual = 10m,
            PrecioAnual = 100m,
            MaxUsuarios = 5,
            MaxProductos = 100,
            MaxTransaccionesMes = 1000,
            Activo = true,
            Orden = 1
        });
        await context.SaveChangesAsync();

        var service = new SuperAdminService(context);

        var negocio = await service.CreateTenantAsync(
            emailAdmin: "tenant-admin@test.com",
            passwordAdmin: NewPassword,
            nombreAdmin: "Tenant",
            apellidoAdmin: "Admin",
            nombre: "Tenant SA",
            cuit: "20-12345678-9",
            direccion: "Calle 1",
            logoUrl: null,
            telefono: null,
            email: null,
            puntoVenta: null,
            condicionVentas: null,
            tipo: Enums.TipoNegocio.Ferreteria,
            activo: true,
            idPlan: 1,
            tipoFacturacion: "Mensual",
            activarSuscripcion: true);

        Assert.NotNull(negocio);
        var storedHash = context.Usuarios.AsNoTracking().Single(u => u.Email == "tenant-admin@test.com").PasswordHash;
        Assert.False(IsLegacySha256Format(storedHash));
        Assert.True(AuthService.VerifyPassword(NewPassword, storedHash));
    }

    [Fact]
    public async Task SeedSuperAdminAsync_ShouldStoreNewFormatHash()
    {
        using var context = CreateInMemoryContext();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SuperAdmin:Email"] = "super@test.com",
                ["SuperAdmin:Password"] = NewPassword
            })
            .Build();

        var seedService = new SeedService(context, configuration);
        await seedService.SeedSuperAdminAsync();

        var storedHash = context.SuperAdmins.AsNoTracking().Single().PasswordHash;
        Assert.False(IsLegacySha256Format(storedHash));
        Assert.True(AuthService.VerifyPassword(NewPassword, storedHash));
    }
}
