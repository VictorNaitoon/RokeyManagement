// @ts-nocheck
/**
 * CompraDetalleDialog — renders the purchase lines and totals.
 * Regression: the eye action used to open a dialog with a placeholder only.
 */

import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { CompraDetalleDialog } from '@/pages/compras/CompraDetalleDialog';
import type { Compra } from '@/types';

const compra: Compra = {
  id: 7,
  numeroComprobante: 'FACT-0007',
  idProveedor: 2,
  nombreProveedor: 'Bronces del Sur',
  fechaCompra: '2026-12-10T12:00:00Z',
  totalGasto: 1500,
  anulada: false,
  detalles: [
    {
      id: 1,
      idProducto: 10,
      nombreProducto: 'Filtro de bronce',
      cantidad: 3,
      precioUnitario: 500,
    },
  ],
};

describe('CompraDetalleDialog', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root?.unmount());
    container.remove();
    document.body.innerHTML = '';
  });

  it('shows supplier, purchase lines and total', () => {
    act(() => {
      root?.render(
        <CompraDetalleDialog open onOpenChange={() => {}} compra={compra} />,
      );
    });

    const text = document.body.textContent ?? '';
    expect(text).toContain('Detalle de Compra #7');
    expect(text).toContain('Bronces del Sur');
    expect(text).toContain('FACT-0007');
    expect(text).toContain('Filtro de bronce');
    expect(text).toContain('3');
    expect(text).toContain('$500,00');
    expect(text).toContain('$1.500,00');
  });

  it('shows the cancellation reason for an annulled purchase', () => {
    act(() => {
      root?.render(
        <CompraDetalleDialog
          open
          onOpenChange={() => {}}
          compra={{ ...compra, anulada: true, motivoAnulacion: 'Error de carga' }}
        />,
      );
    });

    const text = document.body.textContent ?? '';
    expect(text).toContain('Anulada');
    expect(text).toContain('Motivo de anulación');
    expect(text).toContain('Error de carga');
  });
});
