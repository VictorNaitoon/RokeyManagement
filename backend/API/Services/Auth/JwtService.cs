using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using API.Models;

namespace API.Services.Auth
{
    public interface IJwtService
    {
        string GenerateToken(Usuario usuario);
        string GenerateSuperAdminToken(Models.SuperAdmin superAdmin);
        string GenerateClienteToken(Cliente cliente);
        /// <summary>
        /// Genera un access token a partir de claims existentes (usado en refresh token)
        /// </summary>
        string GenerateTokenFromRefreshClaims(int userId, string email, int negocioId, string rol);
    }

    public class JwtService : IJwtService
    {
        private readonly IConfiguration _configuration;
        private readonly SigningCredentials _credentials;

        public JwtService(IConfiguration configuration)
        {
            _configuration = configuration;

            var jwtKey = configuration["Jwt:Key"];
            if (string.IsNullOrWhiteSpace(jwtKey))
            {
                throw new InvalidOperationException("Jwt:Key is not configured.");
            }

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            _credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        }

        public string GenerateToken(Usuario usuario)
        {
            // Mapeo seguro del rol — maneja roles viejos en la base de datos
            var rol = MapRole(usuario.Rol);

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, usuario.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, usuario.Email),
                new Claim("negocioId", usuario.Id_negocio.ToString()),
                new Claim("rol", rol),
                new Claim(System.Security.Claims.ClaimTypes.Role, rol), // Para que ASP.NET Core lo reconozca
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            var token = new JwtSecurityToken(
                issuer: _configuration["Jwt:Issuer"] ?? "RoKeyAPI",
                audience: _configuration["Jwt:Audience"] ?? "RoKeyApp",
                claims: claims,
                expires: DateTime.UtcNow.AddHours(8),
                signingCredentials: _credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        /// <summary>
        /// Mapea el rol del enum al string correcto, manejando valores viejos o desconocidos
        /// </summary>
        private static string MapRole(Models.Enums.RolUsuario rol)
        {
            return rol switch
            {
                Models.Enums.RolUsuario.Dueño => "Dueño",
                Models.Enums.RolUsuario.Gerente => "Gerente",
                Models.Enums.RolUsuario.Empleado => "Empleado",
                // Fallback para roles viejos en la base de datos
                _ => "Empleado" // default seguro
            };
        }

        public string GenerateSuperAdminToken(Models.SuperAdmin superAdmin)
        {
            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, superAdmin.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, superAdmin.Email),
                new Claim("rol", superAdmin.Rol),
                new Claim(System.Security.Claims.ClaimTypes.Role, superAdmin.Rol),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            var token = new JwtSecurityToken(
                issuer: _configuration["Jwt:Issuer"] ?? "RoKeyAPI",
                audience: _configuration["Jwt:Audience"] ?? "RoKeyApp",
                claims: claims,
                expires: DateTime.UtcNow.AddHours(8),
                signingCredentials: _credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        public string GenerateClienteToken(Cliente cliente)
        {
            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, cliente.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, cliente.Email ?? ""),
                new Claim("negocioId", cliente.Id_negocio.ToString()),
                new Claim("rol", "Cliente"),
                new Claim(System.Security.Claims.ClaimTypes.Role, "Cliente"),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            var token = new JwtSecurityToken(
                issuer: _configuration["Jwt:Issuer"] ?? "RoKeyAPI",
                audience: _configuration["Jwt:Audience"] ?? "RoKeyApp",
                claims: claims,
                expires: DateTime.UtcNow.AddHours(24), // 24 horas para clientes
                signingCredentials: _credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        /// <summary>
        /// Genera un access token a partir de claims existentes.
        /// Usado durante refresh token para mantener la sesión sin re-autenticación.
        /// </summary>
        public string GenerateTokenFromRefreshClaims(int userId, string email, int negocioId, string rol)
        {
            // Determinar tiempo de expiración según el rol
            var expirationHours = rol switch
            {
                "Cliente" => 24,
                _ => 8 // Dueño, Gerente, Empleado, SuperAdmin
            };

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, email),
                new Claim("negocioId", negocioId.ToString()),
                new Claim("rol", rol),
                new Claim(System.Security.Claims.ClaimTypes.Role, rol),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            var token = new JwtSecurityToken(
                issuer: _configuration["Jwt:Issuer"] ?? "RoKeyAPI",
                audience: _configuration["Jwt:Audience"] ?? "RoKeyApp",
                claims: claims,
                expires: DateTime.UtcNow.AddHours(expirationHours),
                signingCredentials: _credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
