using API.Services.Common;
using FluentValidation;
using API.DTO.Request.Presupuestos;

namespace API.DTO.Request.Presupuestos
{
    public class CreatePresupuestoValidator : AbstractValidator<CreatePresupuestoRequest>
    {
        private readonly TimeProvider _timeProvider;

        public CreatePresupuestoValidator(TimeProvider? timeProvider = null)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;

            RuleFor(x => x.Detalles)
                .NotEmpty().WithMessage("El presupuesto debe tener al menos un producto.");

            RuleFor(x => x.FechaVencimiento)
                .Must(fecha => fecha.HasValue && fecha.Value.Date > ArgentinaTime.Today(_timeProvider))
                .WithMessage("La fecha de vencimiento debe ser futura.")
                .When(x => x.FechaVencimiento.HasValue);

            RuleForEach(x => x.Detalles).ChildRules(detalle =>
            {
                detalle.RuleFor(d => d.IdProducto)
                    .GreaterThan(0)
                    .WithMessage("El ID del producto debe ser mayor a 0.");

                detalle.RuleFor(d => d.Cantidad)
                    .GreaterThan(0)
                    .WithMessage("La cantidad debe ser mayor a cero.");

                detalle.RuleFor(d => d.PrecioPactado)
                    .GreaterThanOrEqualTo(0)
                    .WithMessage("El precio pactado no puede ser negativo.");
            });
        }
    }
}
