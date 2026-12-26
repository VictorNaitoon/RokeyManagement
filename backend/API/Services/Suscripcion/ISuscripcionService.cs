using API.DTO.Request.Suscripcion;
using API.DTO.Response.Suscripcion;
using static API.Models.Enums;

namespace API.Services.Suscripcion
{
    /// <summary>
    /// Servicio para gestionar suscripciones de negocios
    /// </summary>
    public interface ISuscripcionService
    {
        /// <summary>
        /// Obtiene la suscripción activa de un negocio
        /// </summary>
        Task<SuscripcionResponse?> GetSuscripcionByNegocioAsync(int idNegocio, CancellationToken ct = default);

        /// <summary>
        /// Crea una nueva suscripción para un negocio
        /// </summary>
        /// <param name="permitirActivacion">
        /// Solo true desde el panel de SuperAdmin. Con false (clientes) la suscripción queda PendientePago.
        /// </param>
        Task<SuscripcionResponse> CreateSuscripcionAsync(int idNegocio, SuscripcionRequest request, bool permitirActivacion = false, CancellationToken ct = default);

        /// <summary>
        /// Actualiza la suscripción (upgrade/downgrade de plan)
        /// </summary>
        /// <param name="permitirActivacion">
        /// Solo true desde el panel de SuperAdmin. Con false (clientes), solo se permite modificar una suscripción Activa.
        /// </param>
        Task<SuscripcionResponse> UpdateSuscripcionAsync(int idNegocio, SuscripcionRequest request, bool permitirActivacion = false, CancellationToken ct = default);

        /// <summary>
        /// Cancela la suscripción de un negocio
        /// </summary>
        Task<SuscripcionResponse> CancelarSuscripcionAsync(int idNegocio, CancelarSuscripcionRequest request, CancellationToken ct = default);

        /// <summary>
        /// Verifica si el negocio está dentro de los límites de su plan
        /// </summary>
        Task<CheckLimitesResponse> CheckLimitesAsync(int idNegocio, CancellationToken ct = default);

        /// <summary>
        /// Obtiene el estado actual de la suscripción
        /// </summary>
        Task<EstadoSuscripcion?> GetEstadoSuscripcionAsync(int idNegocio, CancellationToken ct = default);
    }
}
