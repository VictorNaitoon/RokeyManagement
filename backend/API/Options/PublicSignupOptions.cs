using Microsoft.Extensions.Configuration;

namespace API.Options
{
    /// <summary>
    /// Configuración del registro público de negocios (register/trial).
    /// </summary>
    public class PublicSignupOptions
    {
        public const string SectionName = "PublicSignup";
        public const int DefaultPermitLimit = 5;
        public const int DefaultWindowSeconds = 60;

        /// <summary>
        /// Habilita los endpoints públicos POST /api/v1/public/register y /trial.
        /// Deshabilitado por defecto en producción.
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// Cantidad máxima de solicitudes permitidas por IP dentro de la ventana.
        /// </summary>
        public int PermitLimit { get; set; } = DefaultPermitLimit;

        /// <summary>
        /// Duración de la ventana de rate limiting, en segundos.
        /// </summary>
        public int WindowSeconds { get; set; } = DefaultWindowSeconds;

        /// <summary>
        /// Lee la configuración de forma tolerante: valores inválidos o fuera de rango
        /// usan los defaults en lugar de fallar al resolver las opciones.
        /// </summary>
        public static PublicSignupOptions FromConfiguration(IConfiguration configuration)
        {
            var section = configuration.GetSection(SectionName);
            return new PublicSignupOptions
            {
                Enabled = bool.TryParse(section[nameof(Enabled)], out var enabled) && enabled,
                PermitLimit = int.TryParse(section[nameof(PermitLimit)], out var permitLimit) && permitLimit > 0
                    ? permitLimit
                    : DefaultPermitLimit,
                WindowSeconds = int.TryParse(section[nameof(WindowSeconds)], out var windowSeconds) && windowSeconds > 0
                    ? windowSeconds
                    : DefaultWindowSeconds
            };
        }
    }
}
