using API.Models;

namespace API.DTO.Request.Ventas
{
    public class RegistrarPagoVentaRequest
    {
        public Enums.MetodoPago MetodoPago { get; set; }
        public decimal Monto { get; set; }
    }
}
