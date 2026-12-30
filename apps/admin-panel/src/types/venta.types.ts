/**
 * Venta Types - TypeScript interfaces for sales (ventas)
 * RoKey MANAGEMENT - Multi-tenant SaaS ERP/POS for locksmiths
 * 
 * These interfaces map to the API responses from /api/v1/ventas endpoints
 */

// ============================================
// Main Entity Types
// ============================================

/**
 * Venta entity - represents a sale
 * GET /api/v1/ventas, GET /api/v1/ventas/{id}
 */
export interface Venta {
  id: number;
  fecha: string;
  totalVenta: number;
  totalPagado: number;
  saldoPendiente: number;
  estado: 'Activa' | 'Anulada';
  idUsuario: number;
  usuarioNombre?: string;
  idCliente?: number | null;
  clienteNombre?: string;
  productos?: string[];
  anulacionFecha?: string | null;
  anulacionUsuarioId?: number | null;
  anulacionUsuarioNombre?: string | null;
  motivoAnulacion?: string | null;
}

/**
 * Response for GET /api/v1/ventas
 * Backend returns VentaListResponse with Items array
 */
export interface VentaListResponse {
  items: Venta[];
  totalCount: number;
  page: number;
  pageSize: number;
}

/**
 * Detalle de venta - sale detail line item
 * GET /api/v1/ventas/{id}/detalles
 */
export interface DetalleVenta {
  id: number;
  idVenta: number;
  idProducto: number;
  productoNombre: string;
  productoCodigo?: string;
  cantidadVendida: number;
  precioUnitario: number;
  subtotal: number;
}

/**
 * Medios de pago del enum MetodoPago del backend.
 * El wire envía el valor numérico (1..5).
 */
export type MetodoPagoVenta =
  | 'Efectivo'
  | 'TarjetaCredito'
  | 'TarjetaDebito'
  | 'Transferencia'
  | 'MercadoPago';

/**
 * Pago - payment record
 * GET /api/v1/ventas/{id}/pagos
 */
export interface Pago {
  id: number;
  idVenta: number;
  metodoPago: MetodoPagoVenta;
  metodoPagoNombre?: string;
  monto: number;
  fechaPago?: string | null;
  idCaja?: number | null;
}

// ============================================
// Request Types
// ============================================

/**
 * Request for creating a new sale
 * POST /api/v1/ventas
 */
export interface CrearVentaRequest {
  idCliente?: number | null;
  detalles: CrearVentaDetalleRequest[];
  pagos: CrearVentaPagoRequest[];
}

export interface CrearVentaDetalleRequest {
  idProducto: number;
  cantidad: number;
  precioUnitario: number;
}

export interface CrearVentaPagoRequest {
  metodoPago: MetodoPagoVenta;
  monto: number;
}

/**
 * Request for registering a later payment against a sale
 * POST /api/v1/ventas/{id}/pagos
 */
export interface RegistrarPagoVentaRequest {
  metodoPago: MetodoPagoVenta;
  monto: number;
}

/**
 * Request for canceling (anulating) a sale
 * POST /api/v1/ventas/{id}/anular
 */
export interface AnularVentaRequest {
  motivo: string;
}

// ============================================
// Filter Types
// ============================================

/**
 * Filter options for ventas listing
 */
export interface VentaFilters {
  fechaDesde?: string;
  fechaHasta?: string;
}

// ============================================
// Modal Types
// ============================================

/**
 * Full venta with details and payments
 */
export interface VentaCompleta {
  venta: Venta;
  detalles: DetalleVenta[];
  pagos: Pago[];
}
