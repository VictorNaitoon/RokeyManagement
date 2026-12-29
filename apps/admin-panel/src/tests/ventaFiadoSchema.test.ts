import { describe, it, expect } from 'vitest';
import { crearVentaSchema } from '@/lib/schemas/venta.schema';
import { evaluarCobroVenta, esClienteHabilitadoFiado } from '@/lib/ventas/fiado';

const detalle = { idProducto: 1, cantidad: 2, precioUnitario: 100 };

describe('crearVentaSchema — fiado con pago parcial', () => {
  it('acepta una venta 100% fiada sin pagos', () => {
    const result = crearVentaSchema.safeParse({ detalles: [detalle], pagos: [] });
    expect(result.success).toBe(true);
  });

  it('acepta una seña menor al total', () => {
    const result = crearVentaSchema.safeParse({
      detalles: [detalle],
      pagos: [{ metodoPago: 'Efectivo', monto: 50 }],
    });
    expect(result.success).toBe(true);
  });

  it('acepta pagos que igualan el total', () => {
    const result = crearVentaSchema.safeParse({
      detalles: [detalle],
      pagos: [{ metodoPago: 'Efectivo', monto: 200 }],
    });
    expect(result.success).toBe(true);
  });

  it('rechaza pagos que superan el total', () => {
    const result = crearVentaSchema.safeParse({
      detalles: [detalle],
      pagos: [{ metodoPago: 'Efectivo', monto: 200.01 }],
    });
    expect(result.success).toBe(false);
    if (!result.success) {
      const issue = result.error.issues.find((i) => i.path.includes('pagos'));
      expect(issue?.message).toBe('La suma de pagos no puede superar el total de la venta');
    }
  });

  it('rechaza montos de pago menores o iguales a cero', () => {
    for (const monto of [0, -10]) {
      const result = crearVentaSchema.safeParse({
        detalles: [detalle],
        pagos: [{ metodoPago: 'Efectivo', monto }],
      });
      expect(result.success).toBe(false);
    }
  });

  it('acepta MercadoPago como método de pago', () => {
    const result = crearVentaSchema.safeParse({
      detalles: [detalle],
      pagos: [{ metodoPago: 'MercadoPago', monto: 200 }],
    });
    expect(result.success).toBe(true);
  });

  it('sigue exigiendo al menos un producto', () => {
    const result = crearVentaSchema.safeParse({ detalles: [], pagos: [] });
    expect(result.success).toBe(false);
  });
});

describe('evaluarCobroVenta — reglas de fiado del POS', () => {
  const clienteFiado = { nombre: 'Juan Pérez', permiteFiado: true };
  const clienteSinFiado = { nombre: 'Cliente Común', permiteFiado: false };
  const consumidorFinal = { nombre: 'Consumidor Final', permiteFiado: true };

  it('100% fiado con cliente habilitado es válido y muestra el saldo fiado', () => {
    const estado = evaluarCobroVenta({ totalVenta: 200, totalPagos: 0, cliente: clienteFiado });
    expect(estado).toMatchObject({
      excedeTotal: false,
      requiereFiado: true,
      clienteHabilitaFiado: true,
      saldoFiado: 200,
      cobroValido: true,
      error: null,
    });
  });

  it('con seña parcial y cliente habilitado deja el resto como saldo fiado', () => {
    const estado = evaluarCobroVenta({ totalVenta: 200, totalPagos: 50, cliente: clienteFiado });
    expect(estado.requiereFiado).toBe(true);
    expect(estado.saldoFiado).toBe(150);
    expect(estado.cobroValido).toBe(true);
    expect(estado.error).toBeNull();
  });

  it('con pago completo no requiere cliente', () => {
    const estado = evaluarCobroVenta({ totalVenta: 200, totalPagos: 200, cliente: null });
    expect(estado.requiereFiado).toBe(false);
    expect(estado.saldoFiado).toBe(0);
    expect(estado.cobroValido).toBe(true);
    expect(estado.error).toBeNull();
  });

  it('sin cliente y con saldo pendiente es inválido con error claro', () => {
    const estado = evaluarCobroVenta({ totalVenta: 200, totalPagos: 50, cliente: null });
    expect(estado.clienteHabilitaFiado).toBe(false);
    expect(estado.cobroValido).toBe(false);
    expect(estado.error).toMatch(/cliente habilitado para fiado/i);
  });

  it('cliente que no permite fiado con saldo pendiente es inválido', () => {
    const estado = evaluarCobroVenta({ totalVenta: 200, totalPagos: 50, cliente: clienteSinFiado });
    expect(estado.cobroValido).toBe(false);
    expect(estado.error).toMatch(/no permite fiado/i);
  });

  it('pagos que superan el total son inválidos', () => {
    const estado = evaluarCobroVenta({ totalVenta: 200, totalPagos: 250, cliente: clienteFiado });
    expect(estado.excedeTotal).toBe(true);
    expect(estado.cobroValido).toBe(false);
    expect(estado.error).toMatch(/superar el total/i);
  });

  it('Consumidor Final nunca habilita fiado aunque tenga permiteFiado=true', () => {
    expect(esClienteHabilitadoFiado(consumidorFinal)).toBe(false);
    expect(esClienteHabilitadoFiado(clienteFiado)).toBe(true);
    expect(esClienteHabilitadoFiado(null)).toBe(false);
  });
});
