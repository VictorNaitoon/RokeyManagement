using FluentValidation;

namespace API.DTO.Request.Ventas
{
    public class RegistrarPagoVentaValidator : AbstractValidator<RegistrarPagoVentaRequest>
    {
        public RegistrarPagoVentaValidator()
        {
            RuleFor(x => x.MetodoPago)
                .IsInEnum()
                .WithMessage("El método de pago no es válido.");

            RuleFor(x => x.Monto)
                .GreaterThan(0)
                .WithMessage("El monto del pago debe ser mayor a cero.");
        }
    }
}
