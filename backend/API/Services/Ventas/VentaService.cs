using API.Data;
using API.DTO.Request.Ventas;
using API.DTO.Response.Ventas;
using API.Models;
using API.Services.Auditoria;
using API.Services.Caja;
using API.Services.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace API.Services.Ventas
{
    public class VentaService : IVentaService
    {
        private readonly AppDbContext _context;
        private readonly ICurrentUserService _currentUser;
        private readonly ICajaService _cajaService;
        private readonly IAuditoriaService _auditoriaService;
        private readonly ILogger<VentaService> _logger;

        public VentaService(AppDbContext context, ICurrentUserService currentUser, ICajaService cajaService, IAuditoriaService auditoriaService, ILogger<VentaService> logger)
        {
            _context = context;
            _currentUser = currentUser;
            _cajaService = cajaService;
            _auditoriaService = auditoriaService;
            _logger = logger;
        }

        public async Task<VentaResponse> CrearVentaAsync(CrearVentaRequest request, CancellationToken ct)
        {
            // 1. Validar que el negocio existe y está activo
            var negocio = await _context.Negocios.FindAsync(new object[] { _currentUser.NegocioId }, ct);
            if (negocio == null)
            {
                throw new InvalidOperationException("Negocio no encontrado");
            }

            // Nota: La verificación de Estado == Inactivo ahora se maneja centralmente en SubscriptionBlockingMiddleware

            // 1.5. Validar que hay una caja abierta y resolver su ID para la venta y los pagos
            if (!await _cajaService.TieneCajaAbiertaAsync(_currentUser.NegocioId, ct))
            {
                throw new InvalidOperationException("No hay una caja abierta. Abra una caja antes de registrar ventas.");
            }

            // Puede ser null si la caja se cierra entre la validación y el registro del movimiento;
            // en ese caso el movimiento falla dentro de la transacción y se revierte todo.
            var cajaAbiertaId = await _context.Cajas
                .Where(c => c.Id_negocio == _currentUser.NegocioId && c.Estado == "Abierta")
                .Select(c => (int?)c.Id)
                .FirstOrDefaultAsync(ct);

            // 2. Validar que todos los productos existen y pertenecen al mismo negocio.
            //    AsNoTracking: el stock se muta solo con UPDATE atómico; una entidad trackeada
            //    con StockActual viejo pisaría el valor real al guardar.
            var productoIds = request.Detalles.Select(d => d.IdProducto).Distinct().ToList();
            var productos = await _context.Productos
                .AsNoTracking()
                .Where(p => productoIds.Contains(p.Id) && p.Id_negocio == _currentUser.NegocioId && p.Activo)
                .ToDictionaryAsync(p => p.Id, ct);

            if (productos.Count != productoIds.Count)
            {
                throw new InvalidOperationException("Uno o más productos no existen o no pertenecen al negocio");
            }

            // 3. Agregar cantidades por producto (un producto puede venir repetido en Detalles)
            //    y validar stock como fast-fail; la garantía real es el UPDATE condicional
            //    dentro de la transacción.
            var cantidadesPorProducto = request.Detalles
                .GroupBy(d => d.IdProducto)
                .ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));

            foreach (var (productoId, cantidad) in cantidadesPorProducto.OrderBy(kv => kv.Key))
            {
                var producto = productos[productoId];
                if (!producto.EsServicio && producto.StockActual < cantidad)
                {
                    throw new InvalidOperationException($"Stock insuficiente para el producto: {producto.Nombre}. Stock actual: {producto.StockActual}");
                }
            }

            // 4. Calcular total de la venta
            var totalVenta = request.Detalles.Sum(d => d.Cantidad * d.PrecioUnitario);

            // 5. Resolver el cliente: id existente, nombre escrito o "Consumidor Final"
            var cliente = await ResolverClienteAsync(request, ct);

            // 6. Validar pagos: cada uno > 0 y la suma no puede superar el total.
            //    La lista vacía es válida (venta 100% fiada).
            var pagos = request.Pagos ?? new List<DTO.Request.Ventas.PagoRequest>();
            if (pagos.Any(p => p.Monto <= 0))
            {
                throw new InvalidOperationException("El monto del pago debe ser mayor a cero.");
            }

            var sumaPagos = pagos.Sum(p => p.Monto);
            if (sumaPagos > totalVenta)
            {
                throw new InvalidOperationException("La suma de pagos no puede superar el total de la venta.");
            }

            // 7. Validar crédito solo por el monto impago (fiado)
            var montoFiado = totalVenta - sumaPagos;
            await ValidarCreditoClienteAsync(cliente, montoFiado, ct);

            var idCliente = cliente.Id;
            var fechaVenta = DateTime.UtcNow;

            // 8. Usar transacción para atomicidad
            using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                // 9. Descontar stock con UPDATE condicional atómico por producto, en orden de Id
                //    (anti-deadlock). Si otra venta concurrente ya tomó las unidades, el WHERE
                //    afecta 0 filas: se revierte toda la transacción con stock insuficiente.
                var stockNuevoPorProducto = new Dictionary<int, int>();
                foreach (var (productoId, cantidad) in cantidadesPorProducto.OrderBy(kv => kv.Key))
                {
                    var producto = productos[productoId];
                    if (producto.EsServicio) continue;

                    var descontado = await StockAtomico.DescontarAsync(
                        _context, _currentUser.NegocioId, productoId, cantidad, ct);

                    if (!descontado)
                    {
                        var stockActual = await StockAtomico.ObtenerStockAsync(
                            _context, _currentUser.NegocioId, productoId, ct) ?? 0;
                        throw new InvalidOperationException(
                            $"Stock insuficiente para el producto: {producto.Nombre}. Stock actual: {stockActual}");
                    }

                    var stockNuevo = await StockAtomico.ObtenerStockAsync(
                        _context, _currentUser.NegocioId, productoId, ct) ?? 0;
                    stockNuevoPorProducto[productoId] = stockNuevo;
                }

                // 10. Crear la venta (IdCaja registra dónde se devengó aunque no haya movimiento)
                var venta = new Venta
                {
                    Id_negocio = _currentUser.NegocioId,
                    IdUsuario = _currentUser.UserId,
                    IdCliente = idCliente,
                    FechaVenta = fechaVenta,
                    TotalVenta = totalVenta,
                    IdCaja = cajaAbiertaId
                };

                _context.Ventas.Add(venta);
                await _context.SaveChangesAsync(ct);

                // 11. Crear detalles de venta (una línea por ítem pedido, precio histórico)
                foreach (var detalle in request.Detalles)
                {
                    var detalleVenta = new DetalleVenta
                    {
                        IdVenta = venta.Id,
                        IdProducto = detalle.IdProducto,
                        Cantidad = detalle.Cantidad,
                        PrecioUnitario = detalle.PrecioUnitario // Precio histórico
                    };

                    _context.DetallesVenta.Add(detalleVenta);
                }

                // 12. Un MovimientoStock por producto con la cantidad total agregada, usando
                //     los valores reales releídos dentro de la transacción.
                foreach (var (productoId, cantidad) in cantidadesPorProducto.OrderBy(kv => kv.Key))
                {
                    var producto = productos[productoId];
                    if (producto.EsServicio) continue;

                    var stockNuevo = stockNuevoPorProducto[productoId];
                    var stockAnterior = stockNuevo + cantidad;

                    _context.MovimientosStock.Add(new MovimientoStock
                    {
                        Id_negocio = _currentUser.NegocioId,
                        IdProducto = productoId,
                        IdUsuario = _currentUser.UserId,
                        IdVenta = venta.Id,
                        FechaMovimiento = DateTime.UtcNow,
                        Cantidad = cantidad,
                        TipoMovimiento = Enums.TipoMovimiento.VentaSalida,
                        StockAnterior = stockAnterior,
                        StockNuevo = stockNuevo,
                        Motivo = $"Venta #{venta.Id}"
                    });

                    // 13. Verificar stock bajo (no bloquea, solo alerta)
                    if (stockNuevo <= producto.StockMinimo)
                    {
                        _logger.LogWarning(
                            "Stock bajo para producto {ProductoId} ({ProductoNombre}). Stock actual: {StockActual}, Mínimo: {StockMinimo}",
                            productoId, producto.Nombre, stockNuevo, producto.StockMinimo);
                    }
                }

                // 14. Crear pagos (plata real recibida) con su metadata de cobro
                foreach (var pago in pagos)
                {
                    var nuevoPago = new Pago
                    {
                        IdVenta = venta.Id,
                        MetodoPago = pago.MetodoPago,
                        Monto = pago.Monto,
                        FechaPago = fechaVenta,
                        IdUsuario = _currentUser.UserId,
                        IdCaja = cajaAbiertaId
                    };

                    _context.Pagos.Add(nuevoPago);
                }

                await _context.SaveChangesAsync(ct);

                // 15. Registrar movimiento de caja automático (Ingreso) por lo cobrado,
                //     dentro de la misma transacción. Si Σ Pagos == 0 (100% fiado) no hay movimiento.
                //     Si falla, se revierte la venta completa (venta, detalles, pagos y stock).
                if (sumaPagos > 0)
                {
                    await _cajaService.AgregarMovimientoAsync(
                        new DTO.Request.Caja.AgregarMovimientoCajaRequest
                        {
                            Tipo = "Ingreso",
                            Monto = sumaPagos,
                            Descripcion = $"Venta #{venta.Id}"
                        },
                        _currentUser.UserId,
                        _currentUser.NegocioId,
                        ct);
                }

                await transaction.CommitAsync(ct);

                _logger.LogInformation("Venta {VentaId} creada exitosamente por usuario {UsuarioId}", venta.Id, _currentUser.UserId);

                // 16. Registrar auditoría
                await _auditoriaService.RegistrarAsync(
                    "Venta",
                    venta.Id,
                    "CREATE",
                    null,
                    new
                    {
                        venta.TotalVenta,
                        venta.IdCliente,
                        Estado = "Activa"
                    });

                // 17. Retornar la venta creada
                return await ObtenerVentaPorIdAsync(venta.Id, ct)
                    ?? throw new InvalidOperationException("Error al recuperar la venta creada");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogError(ex, "Error al crear venta");
                throw;
            }
        }

        public async Task<VentaResponse> AnularVentaAsync(int ventaId, AnularVentaRequest request, CancellationToken ct)
        {
            // 1. Verificar que el usuario es Admin
            if (!_currentUser.IsAdmin)
            {
                throw new UnauthorizedAccessException("Solo el administrador puede anular ventas");
            }

            // 2. Obtener la venta con sus detalles, pagos y factura
            var venta = await _context.Ventas
                .Where(v => v.Id == ventaId && v.Id_negocio == _currentUser.NegocioId)
                .Include(v => v.DetallesVenta)
                    .ThenInclude(d => d.Producto)
                .Include(v => v.Pagos)
                .Include(v => v.Factura)
                .FirstOrDefaultAsync(ct);

            if (venta == null)
            {
                throw new InvalidOperationException("Venta no encontrada");
            }

            // 3. Verificar si tiene factura con CAE y si tiene nota de crédito
            if (venta.Factura != null && !string.IsNullOrEmpty(venta.Factura.CAE))
            {
                var tieneNotaCredito = await _context.Facturas
                    .AnyAsync(f => f.IdVenta == venta.Id && f.TipoFactura == Enums.TipoComprobante.NotaCredito, ct);

                if (!tieneNotaCredito)
                {
                    throw new InvalidOperationException("No se puede anular una venta con factura oficial sin nota de crédito");
                }
            }

            // Dinero realmente cobrado: solo eso se devuelve de la caja al anular.
            var totalCobrado = venta.Pagos?.Sum(p => p.Monto) ?? 0m;

            // 4. Usar transacción
            using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                // 5. Revertir stock con UPDATE relativo atómico por producto (agregado y en
                //    orden de Id para evitar deadlocks). Los valores del movimiento se releen
                //    dentro de la transacción.
                var cantidadesPorProducto = venta.DetallesVenta
                    .GroupBy(d => d.IdProducto)
                    .ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));

                var stockNuevoPorProducto = new Dictionary<int, int>();
                foreach (var (productoId, cantidad) in cantidadesPorProducto.OrderBy(kv => kv.Key))
                {
                    var producto = venta.DetallesVenta.First(d => d.IdProducto == productoId).Producto;
                    if (producto.EsServicio) continue;

                    await StockAtomico.SumarAsync(
                        _context, _currentUser.NegocioId, productoId, cantidad, ct);
                    stockNuevoPorProducto[productoId] = await StockAtomico.ObtenerStockAsync(
                        _context, _currentUser.NegocioId, productoId, ct) ?? 0;
                }

                // 6. Un MovimientoStock de anulación por producto con la cantidad total agregada
                foreach (var (productoId, cantidad) in cantidadesPorProducto.OrderBy(kv => kv.Key))
                {
                    if (!stockNuevoPorProducto.TryGetValue(productoId, out var stockNuevo)) continue;

                    _context.MovimientosStock.Add(new MovimientoStock
                    {
                        Id_negocio = _currentUser.NegocioId,
                        IdProducto = productoId,
                        IdUsuario = _currentUser.UserId,
                        IdVenta = venta.Id,
                        FechaMovimiento = DateTime.UtcNow,
                        Cantidad = cantidad,
                        TipoMovimiento = Enums.TipoMovimiento.VentaAnulacion,
                        StockAnterior = stockNuevo - cantidad,
                        StockNuevo = stockNuevo,
                        Motivo = $"Anulación Venta #{venta.Id}"
                    });

                    _logger.LogInformation(
                        "Stock revertido para producto {ProductoId}. Cantidad: {Cantidad}",
                        productoId, cantidad);
                }

                // 7. Capturar estado antes de modificar para auditoría
                var datosAnteriores = new
                {
                    venta.TotalVenta,
                    venta.IdCliente,
                    Estado = "Activa"
                };

                // 8. Marcar la venta como anulada
                venta.Anulada = true;
                venta.IdUsuarioModificador = _currentUser.UserId;
                _context.Ventas.Update(venta);

                await _context.SaveChangesAsync(ct);

                // 9. Registrar movimiento de caja automático (Egreso por lo cobrado) dentro de la misma transacción.
                //    Si no se cobró nada (100% fiado), no hay movimiento. Si falla, se revierte todo.
                if (totalCobrado > 0)
                {
                    await _cajaService.AgregarMovimientoAsync(
                        new DTO.Request.Caja.AgregarMovimientoCajaRequest
                        {
                            Tipo = "Egreso",
                            Monto = totalCobrado,
                            Descripcion = $"Anulación de Venta #{venta.Id}"
                        },
                        _currentUser.UserId,
                        _currentUser.NegocioId,
                        ct);
                }

                await transaction.CommitAsync(ct);

                // 10. Registrar auditoría
                await _auditoriaService.RegistrarAsync(
                    "Venta",
                    venta.Id,
                    "UPDATE",
                    datosAnteriores,
                    new
                    {
                        venta.TotalVenta,
                        venta.IdCliente,
                        Estado = "Anulada"
                    }, ct);

                _logger.LogInformation("Venta {VentaId} anulada exitosamente por usuario {UsuarioId}. Motivo: {Motivo}",
                    venta.Id, _currentUser.UserId, request.Motivo ?? "Sin motivo");

                // Retornar la venta anulada
                return await ObtenerVentaPorIdAsync(ventaId, ct)
                    ?? throw new InvalidOperationException("Error al recuperar la venta anulada");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogError(ex, "Error al anular venta {VentaId}", ventaId);
                throw;
            }
        }

        public async Task<PagoResponse> RegistrarPagoVentaAsync(int ventaId, RegistrarPagoVentaRequest request, CancellationToken ct)
        {
            // 1. Obtener la venta del negocio (multi-tenancy)
            var venta = await _context.Ventas
                .FirstOrDefaultAsync(v => v.Id == ventaId && v.Id_negocio == _currentUser.NegocioId, ct);

            if (venta == null)
            {
                throw new InvalidOperationException("Venta no encontrada");
            }

            if (venta.Anulada)
            {
                throw new InvalidOperationException("No se pueden registrar pagos para una venta anulada.");
            }

            // 2. Calcular saldo pendiente real desde los pagos registrados
            var totalPagado = await _context.Pagos
                .Where(p => p.IdVenta == venta.Id)
                .SumAsync(p => (decimal?)p.Monto, ct) ?? 0m;
            var saldoPendiente = Math.Max(venta.TotalVenta - totalPagado, 0m);

            if (saldoPendiente <= 0)
            {
                throw new InvalidOperationException("La venta ya está completamente pagada.");
            }

            if (request.Monto > saldoPendiente)
            {
                throw new InvalidOperationException(
                    $"El monto del pago supera el saldo pendiente de la venta (${saldoPendiente:N2}).");
            }

            // 3. Exigir caja abierta: el cobro entra a la caja actual
            var cajaAbiertaId = await _context.Cajas
                .Where(c => c.Id_negocio == _currentUser.NegocioId && c.Estado == "Abierta")
                .Select(c => (int?)c.Id)
                .FirstOrDefaultAsync(ct);

            if (cajaAbiertaId == null)
            {
                throw new InvalidOperationException("No hay una caja abierta para agregar movimientos.");
            }

            // 4. Transacción: Pago + MovimientoCaja juntos o ninguno
            using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                var pago = new Pago
                {
                    IdVenta = venta.Id,
                    MetodoPago = request.MetodoPago,
                    Monto = request.Monto,
                    FechaPago = DateTime.UtcNow,
                    IdUsuario = _currentUser.UserId,
                    IdCaja = cajaAbiertaId
                };

                _context.Pagos.Add(pago);
                await _context.SaveChangesAsync(ct);

                await _cajaService.AgregarMovimientoAsync(
                    new DTO.Request.Caja.AgregarMovimientoCajaRequest
                    {
                        Tipo = "Ingreso",
                        Monto = request.Monto,
                        Descripcion = $"Cobro Venta #{venta.Id}"
                    },
                    _currentUser.UserId,
                    _currentUser.NegocioId,
                    ct);

                await transaction.CommitAsync(ct);

                await _auditoriaService.RegistrarAsync(
                    "Venta",
                    venta.Id,
                    "PAGO",
                    new
                    {
                        TotalVenta = venta.TotalVenta,
                        TotalPagado = totalPagado,
                        SaldoPendiente = saldoPendiente
                    },
                    new
                    {
                        pago.Id,
                        pago.MetodoPago,
                        pago.Monto,
                        TotalPagado = totalPagado + request.Monto,
                        SaldoPendiente = saldoPendiente - request.Monto
                    },
                    ct);

                _logger.LogInformation(
                    "Pago {PagoId} registrado para venta {VentaId} por usuario {UsuarioId}",
                    pago.Id, venta.Id, _currentUser.UserId);

                return new PagoResponse
                {
                    Id = pago.Id,
                    MetodoPago = pago.MetodoPago,
                    MetodoPagoNombre = pago.MetodoPago.ToString(),
                    Monto = pago.Monto,
                    FechaPago = pago.FechaPago,
                    IdCaja = pago.IdCaja
                };
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(ct);
                _logger.LogError(ex, "Error al registrar pago para venta {VentaId}", ventaId);
                throw;
            }
        }

        public async Task<VentaResponse?> ObtenerVentaPorIdAsync(int ventaId, CancellationToken ct)
        {
            var venta = await _context.Ventas
                .Where(v => v.Id == ventaId && v.Id_negocio == _currentUser.NegocioId)
                .Include(v => v.DetallesVenta)
                    .ThenInclude(d => d.Producto)
                .Include(v => v.Pagos)
                .Include(v => v.Usuario)
                .Include(v => v.Cliente)
                .FirstOrDefaultAsync(ct);

            if (venta == null)
            {
                return null;
            }

            _logger.LogInformation("ObtenerVentaPorIdAsync - VentaId: {VentaId}, IdCliente: {IdCliente}, ClienteNombre: {NombreCliente}", 
                venta.Id, venta.IdCliente, venta.Cliente?.Nombre);

            return MapToVentaResponse(venta);
        }

        public async Task<VentaListResponse> ObtenerTodasLasVentasAsync(
            int page, 
            int pageSize, 
            DateTime? fechaDesde, 
            DateTime? fechaHasta, 
            CancellationToken ct)
        {
            var query = _context.Ventas
                .Where(v => v.Id_negocio == _currentUser.NegocioId)
                .Include(v => v.Usuario)
                .Include(v => v.Cliente)
                .Include(v => v.Pagos)
                .AsQueryable();

            // Filtrar por rango de fechas: fechaDesde/fechaHasta son dias calendario de Argentina (UTC-3)
            if (fechaDesde.HasValue)
            {
                var desdeUtc = ArgentinaTime.LocalDateToUtcStart(fechaDesde.Value);
                query = query.Where(v => v.FechaVenta >= desdeUtc);
            }

            if (fechaHasta.HasValue)
            {
                var hastaUtc = ArgentinaTime.LocalDateToUtcEnd(fechaHasta.Value);
                query = query.Where(v => v.FechaVenta <= hastaUtc);
            }

            // Contar total
            var totalCount = await query.CountAsync(ct);

            // Paginar
            var ventas = await query
                .OrderByDescending(v => v.FechaVenta)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(v => new VentaListItem
                {
                    Id = v.Id,
                    Fecha = v.FechaVenta,
                    TotalVenta = v.TotalVenta,
                    TotalPagado = v.Pagos != null ? v.Pagos.Sum(p => p.Monto) : 0m,
                    SaldoPendiente = v.Pagos != null ? Math.Max(v.TotalVenta - v.Pagos.Sum(p => p.Monto), 0m) : v.TotalVenta,
                    NombreUsuario = v.Usuario != null ? v.Usuario.Nombre + " " + v.Usuario.Apellido : null,
                    NombreCliente = v.Cliente != null ? v.Cliente.Nombre : null,
                    Estado = v.Anulada ? "Anulada" : "Activa",
                    Productos = v.DetallesVenta
                        .OrderBy(d => d.Id)
                        .Select(d => d.Producto.Nombre)
                        .ToList()
                })
                .ToListAsync(ct);

            // Log para debugging
            _logger.LogInformation("ObtenerTodasLasVentasAsync - NegocioId: {NegocioId}, VentasCount: {Count}, PrimeraVenta: Id={Id}, NombreCliente={NombreCliente}", 
                _currentUser.NegocioId, ventas.Count, ventas.FirstOrDefault()?.Id, ventas.FirstOrDefault()?.NombreCliente);

            return new VentaListResponse
            {
                Items = ventas,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<List<DetalleVentaResponse>> ObtenerDetallesVentaAsync(int ventaId, CancellationToken ct)
        {
            // Primero verificar que la venta pertenece al negocio
            var venta = await _context.Ventas
                .Where(v => v.Id == ventaId && v.Id_negocio == _currentUser.NegocioId)
                .FirstOrDefaultAsync(ct);

            if (venta == null)
            {
                throw new InvalidOperationException("Venta no encontrada");
            }

            var detalles = await _context.DetallesVenta
                .Where(d => d.IdVenta == ventaId)
                .Include(d => d.Producto)
                .Select(d => new DetalleVentaResponse
                {
                    Id = d.Id,
                    IdProducto = d.IdProducto,
                    NombreProducto = d.Producto != null ? d.Producto.Nombre : null,
                    Cantidad = d.Cantidad,
                    PrecioUnitario = d.PrecioUnitario,
                    Subtotal = d.Cantidad * d.PrecioUnitario
                })
                .ToListAsync(ct);

            return detalles;
        }

        public async Task<List<PagoResponse>> ObtenerPagosVentaAsync(int ventaId, CancellationToken ct)
        {
            // Primero verificar que la venta pertenece al negocio
            var venta = await _context.Ventas
                .Where(v => v.Id == ventaId && v.Id_negocio == _currentUser.NegocioId)
                .FirstOrDefaultAsync(ct);

            if (venta == null)
            {
                throw new InvalidOperationException("Venta no encontrada");
            }

            var pagos = await _context.Pagos
                .Where(p => p.IdVenta == ventaId)
                .Select(p => new PagoResponse
                {
                    Id = p.Id,
                    MetodoPago = p.MetodoPago,
                    MetodoPagoNombre = p.MetodoPago.ToString(),
                    Monto = p.Monto,
                    FechaPago = p.FechaPago,
                    IdCaja = p.IdCaja
                })
                .ToListAsync(ct);

            return pagos;
        }

        private VentaResponse MapToVentaResponse(Venta venta)
        {
            var detalles = venta.DetallesVenta?.Select(d => new DetalleVentaResponse
            {
                Id = d.Id,
                IdProducto = d.IdProducto,
                NombreProducto = d.Producto?.Nombre,
                Cantidad = d.Cantidad,
                PrecioUnitario = d.PrecioUnitario,
                Subtotal = d.Cantidad * d.PrecioUnitario
            }).ToList() ?? new List<DetalleVentaResponse>();

            var pagos = venta.Pagos?.Select(p => new PagoResponse
            {
                Id = p.Id,
                MetodoPago = p.MetodoPago,
                MetodoPagoNombre = p.MetodoPago.ToString(),
                Monto = p.Monto,
                FechaPago = p.FechaPago,
                IdCaja = p.IdCaja
            }).ToList() ?? new List<PagoResponse>();

            var totalPagado = venta.Pagos?.Sum(p => p.Monto) ?? 0m;
            var saldoPendiente = Math.Max(venta.TotalVenta - totalPagado, 0m);

            return new VentaResponse
            {
                Id = venta.Id,
                Fecha = venta.FechaVenta,
                TotalVenta = venta.TotalVenta,
                IdUsuario = venta.IdUsuario,
                NombreUsuario = venta.Usuario != null ? venta.Usuario.Nombre + " " + venta.Usuario.Apellido : null,
                IdCliente = venta.IdCliente > 0 ? venta.IdCliente : null,
                NombreCliente = venta.Cliente?.Nombre,
                Estado = venta.Anulada ? "Anulada" : "Activa",
                TotalPagado = totalPagado,
                SaldoPendiente = saldoPendiente,
                Detalles = detalles,
                Pagos = pagos
            };
        }

        /// <summary>
        /// Resuelve el cliente de la venta:
        /// 1. Si viene <see cref="CrearVentaRequest.IdCliente"/>, debe existir en el negocio.
        /// 2. Si viene <see cref="CrearVentaRequest.NombreCliente"/>, se reutiliza el cliente
        ///    del negocio con ese nombre o se crea uno nuevo.
        /// 3. Si no viene ninguno, se usa el cliente "Consumidor Final".
        /// </summary>
        private async Task<Cliente> ResolverClienteAsync(CrearVentaRequest request, CancellationToken ct)
        {
            if (request.IdCliente.HasValue && request.IdCliente.Value > 0)
            {
                var cliente = await _context.Clientes
                    .FirstOrDefaultAsync(c => c.Id == request.IdCliente.Value
                                              && c.Id_negocio == _currentUser.NegocioId, ct);

                if (cliente == null)
                {
                    throw new InvalidOperationException(
                        "El cliente seleccionado no existe o no pertenece al negocio");
                }

                return cliente;
            }

            var nombre = request.NombreCliente?.Trim();
            if (!string.IsNullOrWhiteSpace(nombre))
            {
                var nombreNormalizado = nombre.ToLower();
                var cliente = await _context.Clientes
                    .FirstOrDefaultAsync(c => c.Id_negocio == _currentUser.NegocioId
                                              && c.Nombre.ToLower() == nombreNormalizado, ct);

                if (cliente != null)
                {
                    return cliente;
                }

                cliente = new Cliente
                {
                    Id_negocio = _currentUser.NegocioId,
                    Nombre = nombre,
                    FechaAlta = DateTime.UtcNow,
                    Activo = true,
                    PermiteFiado = false
                };
                _context.Clientes.Add(cliente);
                await _context.SaveChangesAsync(ct);
                _logger.LogInformation(
                    "Cliente '{NombreCliente}' creado para el negocio {NegocioId}",
                    nombre, _currentUser.NegocioId);

                return cliente;
            }

            // Sin datos de cliente: buscar o crear "Consumidor Final" para este negocio
            var consumidorFinal = await _context.Clientes
                .FirstOrDefaultAsync(c => c.Id_negocio == _currentUser.NegocioId && c.Nombre == "Consumidor Final", ct);

            if (consumidorFinal == null)
            {
                consumidorFinal = new Cliente
                {
                    Id_negocio = _currentUser.NegocioId,
                    Nombre = "Consumidor Final",
                    Apellido = "",
                    Documento = "0",
                    CondicionIVA = "Consumidor Final",
                    Telefono = "",
                    Email = "",
                    Direccion = "",
                    FechaAlta = DateTime.UtcNow,
                    PermiteFiado = false
                };
                _context.Clientes.Add(consumidorFinal);
                await _context.SaveChangesAsync(ct);
                _logger.LogInformation("Cliente 'Consumidor Final' creado para el negocio {NegocioId}", _currentUser.NegocioId);
            }

            return consumidorFinal;
        }

        /// <summary>
        /// Valida el fiado de una venta según el monto impago (<paramref name="montoFiado"/>).
        /// Reglas:
        /// - Venta totalmente pagada (montoFiado &lt;= 0): no aplica validación de crédito.
        /// - "Consumidor Final" no puede comprar a fiado.
        /// - El cliente debe tener PermiteFiado = true.
        /// - LimiteCredito == null con PermiteFiado = true significa sin límite.
        /// - LimiteCredito &lt;= 0 bloquea el fiado.
        /// - El monto impago no puede superar (LimiteCredito - deuda actual).
        /// </summary>
        private async Task ValidarCreditoClienteAsync(
            Cliente cliente,
            decimal montoFiado,
            CancellationToken ct)
        {
            // Venta totalmente pagada (cualquier medio): no hay deuda, no aplica crédito.
            if (montoFiado <= 0)
            {
                return;
            }

            // Consumidor Final nunca accede a fiado, aunque el registro esté editado.
            if (string.Equals(cliente.Nombre?.Trim(), "Consumidor Final", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("No se puede vender a fiado a Consumidor Final.");
            }

            if (!cliente.PermiteFiado)
            {
                throw new InvalidOperationException(
                    $"El cliente '{cliente.Nombre}' no tiene permitido el fiado.");
            }

            if (cliente.LimiteCredito.HasValue && cliente.LimiteCredito.Value <= 0)
            {
                throw new InvalidOperationException(
                    "El cliente tiene el límite de crédito en 0. Configure un límite mayor a 0 o déjelo vacío para permitir ventas a fiado sin límite.");
            }

            // Deuda actual: suma de saldos impagos de ventas activas del cliente.
            var ventasActivas = await _context.Ventas
                .Where(v => v.IdCliente == cliente.Id
                            && v.Id_negocio == _currentUser.NegocioId
                            && !v.Anulada)
                .Select(v => new { v.Id, v.TotalVenta })
                .ToListAsync(ct);

            var ventaIds = ventasActivas.Select(v => v.Id).ToList();
            var pagosPorVenta = ventaIds.Count == 0
                ? new Dictionary<int, decimal>()
                : await _context.Pagos
                    .Where(p => ventaIds.Contains(p.IdVenta))
                    .GroupBy(p => p.IdVenta)
                    .Select(g => new { IdVenta = g.Key, Total = g.Sum(p => p.Monto) })
                    .ToDictionaryAsync(x => x.IdVenta, x => x.Total, ct);

            var deudaActual = ventasActivas.Sum(v =>
                Math.Max(v.TotalVenta - pagosPorVenta.GetValueOrDefault(v.Id, 0m), 0m));

            // LimiteCredito null con PermiteFiado = true: sin límite.
            if (!cliente.LimiteCredito.HasValue)
            {
                _logger.LogDebug(
                    "Cliente {ClienteId} sin límite de crédito (sin límite). Monto fiado: {MontoFiado}",
                    cliente.Id, montoFiado);
                return;
            }

            var creditoDisponible = cliente.LimiteCredito.Value - deudaActual;
            if (montoFiado > creditoDisponible)
            {
                _logger.LogWarning(
                    "Venta rechazada por límite de crédito. Cliente {ClienteId}, Límite: {LimiteCredito}, " +
                    "Saldo pendiente: {SaldoPendiente}, Monto fiado: {MontoFiado}, Crédito disponible: {CreditoDisponible}",
                    cliente.Id, cliente.LimiteCredito, deudaActual, montoFiado, creditoDisponible);

                throw new InvalidOperationException(
                    "La venta excede el límite de crédito del cliente. " +
                    $"Límite: ${cliente.LimiteCredito.Value:N2}, " +
                    $"Saldo pendiente: ${deudaActual:N2}, " +
                    $"Monto fiado: ${montoFiado:N2}, " +
                    $"Crédito disponible: ${creditoDisponible:N2}");
            }

            _logger.LogDebug(
                "Validación de crédito superada. Cliente {ClienteId}, Saldo pendiente: {SaldoPendiente}, " +
                "Monto fiado: {MontoFiado}, Crédito disponible después: {CreditoDisponible}",
                cliente.Id, deudaActual, montoFiado, creditoDisponible - montoFiado);
        }
    }
}
