using FluentValidation;
using API.DTO.Request.Ventas;

namespace API.DTO.Request.Ventas
{
    public class CrearVentaValidator : AbstractValidator<CrearVentaRequest>
    {
        public CrearVentaValidator()
        {
            RuleFor(x => x.Detalles)
                .NotEmpty().WithMessage("La venta debe tener al menos un producto.");

            RuleFor(x => x.NombreCliente)
                .MaximumLength(200)
                .WithMessage("El nombre del cliente no puede exceder 200 caracteres.");

            RuleForEach(x => x.Detalles).ChildRules(detalle =>
            {
                detalle.RuleFor(d => d.IdProducto)
                    .GreaterThan(0)
                    .WithMessage("El ID del producto debe ser mayor a 0.");

                detalle.RuleFor(d => d.Cantidad)
                    .GreaterThan(0)
                    .WithMessage("La cantidad debe ser mayor a cero.");

                detalle.RuleFor(d => d.PrecioUnitario)
                    .GreaterThan(0)
                    .WithMessage("El precio unitario debe ser mayor a cero.");
            });

            // La lista de pagos puede estar vacía (venta 100% fiada).
            RuleFor(x => x.Pagos)
                .NotNull().WithMessage("La lista de pagos no puede ser nula.");

            RuleForEach(x => x.Pagos).ChildRules(pago =>
            {
                pago.RuleFor(p => p.MetodoPago)
                    .IsInEnum()
                    .WithMessage("El método de pago no es válido.");

                pago.RuleFor(p => p.Monto)
                    .GreaterThan(0)
                    .WithMessage("El monto del pago debe ser mayor a cero.");
            });

            // La suma de pagos no puede superar el total. La habilitación de fiado
            // y el límite de crédito se validan en el servicio con el cliente resuelto.
            RuleFor(x => x)
                .Must((request) =>
                {
                    var totalVenta = request.Detalles?.Sum(d => d.Cantidad * d.PrecioUnitario) ?? 0m;
                    var sumaPagos = request.Pagos?.Sum(p => p.Monto) ?? 0m;
                    return sumaPagos <= totalVenta;
                })
                .WithMessage("La suma de pagos no puede superar el total de la venta.");
        }
    }
}
