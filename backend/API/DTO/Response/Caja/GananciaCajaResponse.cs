namespace API.DTO.Response.Caja
{
    /// <summary>
    /// Resumen de una caja: ganancia real (margen por producto vendido), total vendido,
    /// costo de lo vendido y lo cobrado por medio de pago.
    /// Agregado seguro para todos los roles (no expone PrecioCompra por producto).
    /// </summary>
    public class GananciaCajaResponse
    {
        /// <summary>
        /// Suma de (PrecioUnitario - PrecioCompra) * Cantidad de las ventas activas de la caja.
        /// </summary>
        public decimal Ganancia { get; set; }

        /// <summary>
        /// Cantidad de ventas activas consideradas en el cálculo.
        /// </summary>
        public int VentasCantidad { get; set; }

        /// <summary>
        /// Suma de TotalVenta de las ventas activas de la caja.
        /// </summary>
        public decimal TotalVendido { get; set; }

        /// <summary>
        /// Costo de la mercadería vendida: suma de PrecioCompra * Cantidad de las ventas activas.
        /// </summary>
        public decimal CostoVendido { get; set; }

        /// <summary>
        /// Saldo pendiente por cobrar de las ventas activas de la caja (fiado/seña).
        /// </summary>
        public decimal SaldoPendienteCobro { get; set; }

        /// <summary>
        /// Monto cobrado por medio de pago en las ventas activas, ordenado por monto descendente.
        /// </summary>
        public List<PagoPorMetodoResponse> PagosPorMetodo { get; set; } = new();
    }
}
