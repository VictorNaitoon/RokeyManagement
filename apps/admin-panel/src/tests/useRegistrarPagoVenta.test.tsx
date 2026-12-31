// @ts-nocheck
/**
 * useRegistrarPagoVenta: POST /api/v1/ventas/{id}/pagos, mapeo de método e invalidación.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';

const { apiPost } = vi.hoisted(() => ({
  apiPost: vi.fn(),
}));

vi.mock('@/lib/api/axios', () => ({
  api: { get: vi.fn(), post: apiPost, put: vi.fn(), delete: vi.fn() },
}));

vi.mock('sonner', () => ({
  toast: { success: vi.fn(), error: vi.fn() },
}));

import { useRegistrarPagoVenta } from '@/hooks';

describe('useRegistrarPagoVenta', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;
  let queryClient: QueryClient;
  let hook: ReturnType<typeof useRegistrarPagoVenta> | undefined;

  function Harness() {
    hook = useRegistrarPagoVenta();
    return null;
  }

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    queryClient = new QueryClient({
      defaultOptions: { queries: { retry: false, gcTime: Infinity }, mutations: { retry: false } },
    });
    hook = undefined;
    apiPost.mockResolvedValue({ data: { id: 1 } });
  });

  afterEach(() => {
    act(() => root?.unmount());
    queryClient.clear();
    container.remove();
    document.body.innerHTML = '';
    vi.clearAllMocks();
  });

  async function renderHarness() {
    await act(async () => {
      root?.render(
        <QueryClientProvider client={queryClient}>
          <Harness />
        </QueryClientProvider>
      );
    });
  }

  it('envía MetodoPago numérico y monto a /api/v1/ventas/{id}/pagos e invalida cachés', async () => {
    await renderHarness();
    queryClient.setQueryData(['cliente', 2, 'saldo'], { saldoPendiente: 100 });
    queryClient.setQueryData(['ventas'], { ventas: [], total: 0 });
    queryClient.setQueryData(['caja', 'actual'], { tieneCajaAbierta: true });
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries');

    await act(async () => {
      await hook!.mutateAsync({ idVenta: 5, metodoPago: 'MercadoPago', monto: 30 });
    });

    expect(apiPost).toHaveBeenCalledWith('/api/v1/ventas/5/pagos', {
      MetodoPago: 5,
      Monto: 30,
    });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['cliente'] });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['ventas'] });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: ['caja'] });
  });

  it('mapea Transferencia al valor 4 del enum del backend', async () => {
    await renderHarness();

    await act(async () => {
      await hook!.mutateAsync({ idVenta: 7, metodoPago: 'Transferencia', monto: 12.5 });
    });

    expect(apiPost).toHaveBeenCalledWith('/api/v1/ventas/7/pagos', {
      MetodoPago: 4,
      Monto: 12.5,
    });
  });
});
