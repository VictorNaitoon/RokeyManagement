import type { Cliente } from '@/types';

/**
 * Reglas de fiado del POS (venta con pago parcial o 100% fiado).
 * El backend valida el crédito real; acá se evalúa la elegibilidad del cliente
 * y el estado del cobro para habilitar el submit y mostrar errores claros.
 */

const EPSILON = 0.005;

export type ClienteFiadoInput = Pick<Cliente, 'nombre' | 'permiteFiado'> | null | undefined;

export interface CobroVentaInput {
  totalVenta: number;
  totalPagos: number;
  cliente: ClienteFiadoInput;
}

export interface EstadoCobroVenta {
  /** La suma de pagos supera el total de la venta. */
  excedeTotal: boolean;
  /** Queda un saldo pendiente que iría a cuenta corriente. */
  requiereFiado: boolean;
  /** El cliente elegido es real y permite fiado. */
  clienteHabilitaFiado: boolean;
  /** Monto que quedaría a fiado (0 si no requiere fiado). */
  saldoFiado: number;
  /** Si la venta puede registrarse con el cobro actual. */
  cobroValido: boolean;
  /** Error para mostrar en la UI, o null. */
  error: string | null;
}

export function esClienteHabilitadoFiado(cliente: ClienteFiadoInput): boolean {
  if (!cliente || !cliente.permiteFiado) return false;
  return cliente.nombre.trim().toLowerCase() !== 'consumidor final';
}

export function evaluarCobroVenta({ totalVenta, totalPagos, cliente }: CobroVentaInput): EstadoCobroVenta {
  const total = Math.max(totalVenta, 0);
  const pagos = Math.max(totalPagos, 0);
  const excedeTotal = pagos - total > EPSILON;
  const saldo = Math.max(total - pagos, 0);
  const requiereFiado = total > 0 && !excedeTotal && saldo > EPSILON;
  const clienteHabilitaFiado = esClienteHabilitadoFiado(cliente);

  let error: string | null = null;
  if (excedeTotal) {
    error = 'La suma de pagos no puede superar el total de la venta.';
  } else if (requiereFiado && !clienteHabilitaFiado) {
    error = cliente
      ? 'El cliente seleccionado no permite fiado. Elegí un cliente habilitado o completá el pago.'
      : 'Para dejar saldo a fiado, seleccioná un cliente habilitado para fiado.';
  }

  return {
    excedeTotal,
    requiereFiado,
    clienteHabilitaFiado,
    saldoFiado: requiereFiado ? saldo : 0,
    cobroValido: total > 0 && !excedeTotal && (!requiereFiado || clienteHabilitaFiado),
    error,
  };
}
