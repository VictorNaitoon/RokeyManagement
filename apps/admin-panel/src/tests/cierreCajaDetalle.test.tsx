// @ts-nocheck
/**
 * Cierre de caja: total vendido, costo de lo vendido y cobrado por medio de pago,
 * manteniendo la ganancia (monto esperado) como está hoy.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';

const { apiGet, userState } = vi.hoisted(() => ({
  apiGet: vi.fn(),
  userState: {
    isAuthenticated: true,
    user: { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' },
  },
}));

vi.mock('@/lib/api/axios', () => ({
  api: { get: apiGet, post: vi.fn(), put: vi.fn(), delete: vi.fn() },
}));

vi.mock('sonner', () => ({
  toast: { success: vi.fn(), error: vi.fn() },
}));

vi.mock('@/stores/authStore', () => ({
  authStore: () => userState,
}));

vi.mock('react-router-dom', () => ({
  Link: ({ children }: { children?: unknown }) => <a>{children}</a>,
}));

vi.mock('@/components/caja/MovimientoForm', () => ({ MovimientoForm: () => null }));
vi.mock('@/components/caja/MovimientosTable', () => ({ MovimientosTable: () => null }));

import { CajaPage } from '@/pages/caja/CajaPage';

const formatArs = (value: number) =>
  value.toLocaleString('es-AR', { style: 'currency', currency: 'ARS' });

const CAJA = {
  id: 7,
  id_negocio: 1,
  id_usuario_apertura: 1,
  fechaApertura: '2026-12-28T10:00:00.000Z',
  fechaCierre: null,
  montoInicial: 0,
  montoFinal: null,
  estado: 'Abierta',
};

const GANANCIA = {
  ganancia: 230,
  ventasCantidad: 2,
  totalVendido: 480,
  costoVendido: 250,
  saldoPendienteCobro: 0,
  pagosPorMetodo: [
    { metodoPago: 'TarjetaCredito', monto: 250 },
    { metodoPago: 'Efectivo', monto: 230 },
  ],
};

describe('CajaPage — detalle del cierre de caja', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;
  let queryClient: QueryClient;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    queryClient = new QueryClient({
      defaultOptions: {
        queries: { retry: false, gcTime: 0 },
        mutations: { retry: false },
      },
    });
    apiGet.mockImplementation(async (url: string) => {
      if (url === '/api/v1/Caja/actual') {
        return { data: { tieneCajaAbierta: true, caja: CAJA } };
      }
      if (url === '/api/v1/Caja/7/movimientos') {
        return { data: [] };
      }
      if (url === '/api/v1/Caja/7/ganancia') {
        return { data: GANANCIA };
      }
      throw new Error(`URL inesperada: ${url}`);
    });
  });

  afterEach(() => {
    act(() => root?.unmount());
    queryClient.clear();
    container.remove();
    document.body.innerHTML = '';
    vi.clearAllMocks();
  });

  async function renderPage() {
    await act(async () => {
      root?.render(
        <QueryClientProvider client={queryClient}>
          <CajaPage />
        </QueryClientProvider>
      );
    });
    for (let i = 0; i < 50; i += 1) {
      const total = container.querySelector('[data-testid="cierre-total-vendido"]');
      const montoEsperado = [...container.querySelectorAll('p')].find((p) =>
        p.textContent?.includes('Monto esperado')
      );
      const isLoading =
        !total || total.textContent === '…' || montoEsperado?.textContent?.includes('…');
      if (!isLoading) break;
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 10));
      });
    }
  }

  it('muestra total vendido, costo de lo vendido y cobrado por medio de pago sin cambiar la ganancia', async () => {
    await renderPage();

    const totalVendido = container.querySelector('[data-testid="cierre-total-vendido"]');
    const costoVendido = container.querySelector('[data-testid="cierre-costo-vendido"]');
    const pagos = container.querySelector('[data-testid="cierre-pagos-metodo"]');
    const saldoPendiente = container.querySelector('[data-testid="cierre-saldo-pendiente"]');

    expect(totalVendido?.textContent).toBe(formatArs(480));
    expect(costoVendido?.textContent).toBe(formatArs(250));
    expect(pagos?.textContent).toContain('Efectivo');
    expect(pagos?.textContent).toContain(formatArs(230));
    expect(pagos?.textContent).toContain('Tarjeta de Crédito');
    expect(pagos?.textContent).toContain(formatArs(250));
    expect(saldoPendiente?.textContent).toBe(formatArs(0));

    const montoEsperado = [...container.querySelectorAll('p')].find((p) =>
      p.textContent?.includes('Monto esperado')
    );
    expect(montoEsperado?.textContent).toContain(formatArs(230));
  });
});
