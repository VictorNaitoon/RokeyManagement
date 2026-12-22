/**
 * Helpers compartidos para actualizar el negocio (PUT /api/v1/negocio).
 * El endpoint espera el objeto completo, no un update parcial.
 */

import type { ActualizarNegocioRequest, Negocio } from '@/hooks/useNegocio';

/** Mapea el nombre del tipo de negocio (respuesta del backend) al entero que espera el PUT. */
export const negocioTipoToInt: Record<string, number> = {
  Cerrajeria: 0,
  Ferreteria: 1,
  Ambos: 2,
  MotoRepuestos: 2,
  AutoRepuestos: 3,
};

/**
 * Arma el payload completo de PUT /api/v1/negocio a partir del negocio actual,
 * permitiendo pisar solo los campos que se quieren cambiar (por ejemplo bannerURL).
 */
export function buildActualizarNegocioPayload(
  negocio: Negocio,
  overrides: Partial<ActualizarNegocioRequest> = {}
): ActualizarNegocioRequest {
  return {
    nombre: negocio.nombre,
    cuit: negocio.cuit,
    direccion: negocio.direccion,
    telefono: negocio.telefono ?? null,
    email: negocio.email ?? null,
    puntoDeVenta: negocio.puntoDeVenta ?? null,
    condicionVentas: negocio.condicionVentas ?? null,
    logoURL: negocio.logoURL ?? null,
    bannerURL: negocio.bannerURL ?? null,
    bannerPositionX: negocio.bannerPositionX ?? 50,
    bannerPositionY: negocio.bannerPositionY ?? 50,
    tipo: negocioTipoToInt[negocio.tipo] ?? 1,
    ...overrides,
  };
}
