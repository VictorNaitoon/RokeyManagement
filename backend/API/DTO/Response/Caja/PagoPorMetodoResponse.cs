namespace API.DTO.Response.Caja
{
    /// <summary>
    /// Monto cobrado de una caja agrupado por medio de pago.
    /// Agregado seguro para todos los roles (no expone PrecioCompra por producto).
    /// </summary>
    public class PagoPorMetodoResponse
    {
        /// <summary>
        /// Medio de pago (nombre del enum: Efectivo, TarjetaCredito, TarjetaDebito,
        /// TransferenciaBancaria, MercadoPago).
        /// </summary>
        public string MetodoPago { get; set; } = string.Empty;

        /// <summary>
        /// Suma de los pagos de las ventas activas de la caja para este medio.
        /// </summary>
        public decimal Monto { get; set; }
    }
}
