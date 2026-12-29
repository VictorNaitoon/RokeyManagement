// @ts-nocheck
/**
 * ClienteCtaCteDialog: saldo real del cliente, ventas pendientes y registro de cobro.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';

const { apiGet, apiPost, toastSuccess, toastError } = vi.hoisted(() => ({
  apiGet: vi.fn(),
  apiPost: vi.fn(),
  toastSuccess: vi.fn(),
  toastError: vi.fn(),
}));

vi.mock('@/lib/api/axios', () => ({
  api: { get: apiGet, post: apiPost, put: vi.fn(), delete: vi.fn() },
}));

vi.mock('sonner', () => ({
  toast: { success: toastSuccess, error: toastError },
}));

let mockSaldo = {
  idCliente: 2,
  nombreCliente: 'Juan Pérez',
  totalVentasFiado: 300,
  totalPagado: 100,
  saldoPendiente: 200,
  limiteCredito: null,
  creditoDisponible: null,
  permiteFiado: true,
  cantidadVentasPendientes: 1,
  ventasPendientes: [
    {
      id: 1,
      fechaVenta: '2026-12-27T09:00:00.000Z',
      totalVenta: 200,
      estado: 'Pendiente',
      cantidadItems: 2,
      metodosPago: ['Efectivo'],
      totalPagado: 50,
      saldoPendiente: 150,
    },
  ],
};

let mockVentas = {
  items: [
    {
      id: 1,
      fechaVenta: '2026-12-27T09:00:00.000Z',
      totalVenta: 200,
      estado: 'Activa',
      cantidadItems: 2,
      metodosPago: ['Efectivo'],
      totalPagado: 50,
      saldoPendiente: 150,
    },
  ],
  totalCount: 1,
  page: 1,
  pageSize: 10,
};

// Select nativo para operar el formulario en jsdom
vi.mock('@/components/ui/select', () => ({
  Select: ({ value, onValueChange, children }: any) => (
    <select value={value ?? ''} onChange={(e) => onValueChange?.(e.target.value)}>
      {children}
    </select>
  ),
  SelectTrigger: ({ children }: any) => <>{children}</>,
  SelectValue: () => null,
  SelectContent: ({ children }: any) => <>{children}</>,
  SelectItem: ({ value, children }: any) => <option value={value}>{children}</option>,
}));

import { ClienteCtaCteDialog } from '@/pages/clientes/ClienteCtaCteDialog';

const CLIENTE = {
  id: 2,
  nombre: 'Juan',
  apellido: 'Pérez',
  email: 'juan@test.com',
  permiteFiado: true,
  limiteCredito: null,
  activo: true,
};

describe('ClienteCtaCteDialog — cuenta corriente con fiado', () => {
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
    mockSaldo = {
      idCliente: 2,
      nombreCliente: 'Juan Pérez',
      totalVentasFiado: 300,
      totalPagado: 100,
      saldoPendiente: 200,
      limiteCredito: null,
      creditoDisponible: null,
      permiteFiado: true,
      cantidadVentasPendientes: 1,
      ventasPendientes: [
        {
          id: 1,
          fechaVenta: '2026-12-27T09:00:00.000Z',
          totalVenta: 200,
          estado: 'Pendiente',
          cantidadItems: 2,
          metodosPago: ['Efectivo'],
          totalPagado: 50,
          saldoPendiente: 150,
        },
      ],
    };
    mockVentas = {
      items: [
        {
          id: 1,
          fechaVenta: '2026-12-27T09:00:00.000Z',
          totalVenta: 200,
          estado: 'Activa',
          cantidadItems: 2,
          metodosPago: ['Efectivo'],
          totalPagado: 50,
          saldoPendiente: 150,
        },
      ],
      totalCount: 1,
      page: 1,
      pageSize: 10,
    };
    apiGet.mockImplementation(async (url: string) => {
      if (url === '/api/v1/clientes/2/saldo') {
        return { data: mockSaldo };
      }
      if (url === '/api/v1/clientes/2/ventas') {
        return { data: mockVentas };
      }
      throw new Error(`URL inesperada: ${url}`);
    });
    apiPost.mockResolvedValue({ data: { id: 10 } });
  });

  afterEach(() => {
    act(() => root?.unmount());
    queryClient.clear();
    container.remove();
    document.body.innerHTML = '';
    vi.clearAllMocks();
  });

  async function renderDialog() {
    await act(async () => {
      root?.render(
        <QueryClientProvider client={queryClient}>
          <ClienteCtaCteDialog open onOpenChange={() => {}} cliente={CLIENTE} />
        </QueryClientProvider>
      );
    });
    for (let i = 0; i < 50; i += 1) {
      if (document.body.textContent?.includes('Saldo Pendiente')) break;
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 10));
      });
    }
  }

  function text() {
    return document.body.textContent ?? '';
  }

  function findButton(label: string): HTMLButtonElement {
    const button = [...document.body.querySelectorAll('button')].find((b) =>
      b.textContent?.includes(label)
    );
    if (!button) throw new Error(`Botón no encontrado: ${label}`);
    return button as HTMLButtonElement;
  }

  it('muestra saldo, total fiado/pagado, límite "Sin límite" y ventas pendientes con su saldo', async () => {
    await renderDialog();

    const content = text();
    expect(content).toContain('$200.00');
    expect(content).toContain('$300.00');
    expect(content).toContain('$100.00');
    expect(content).toContain('Sin límite');
    expect(content).toContain('Ventas pendientes');
    expect(content).toContain('Venta #1');
    expect(content).toContain('Saldo: $150.00');
    expect(content).toContain('Registrar pago');
  });

  it('muestra el límite numérico cuando el cliente tiene tope de crédito', async () => {
    mockSaldo = { ...mockSaldo, limiteCredito: 1000, creditoDisponible: 800 };
    await renderDialog();

    expect(text()).toContain('$1000.00');
    expect(text()).not.toContain('Sin límite');
  });

  it('registra un pago desde la venta pendiente y refresca la cuenta', async () => {
    await renderDialog();

    await act(async () => {
      findButton('Registrar pago').click();
    });

    const input = document.body.querySelector('input[aria-label="Monto del pago"]') as HTMLInputElement;
    expect(input).not.toBeNull();
    expect(input.value).toBe('150.00');

    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
      setter?.call(input, '40');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });

    await act(async () => {
      findButton('Confirmar pago').click();
    });

    expect(apiPost).toHaveBeenCalledWith('/api/v1/ventas/1/pagos', {
      MetodoPago: 1,
      Monto: 40,
    });
    expect(toastSuccess).toHaveBeenCalled();
    // Invalidación y refetch de saldo/ventas activos
    const saldoCalls = apiGet.mock.calls.filter(([url]) => url === '/api/v1/clientes/2/saldo');
    expect(saldoCalls.length).toBeGreaterThanOrEqual(2);
  });

  it('usa el método de pago elegido en el cobro', async () => {
    await renderDialog();

    await act(async () => {
      findButton('Registrar pago').click();
    });

    const select = document.body.querySelector('select') as HTMLSelectElement;
    expect(select).not.toBeNull();
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')?.set;
      setter?.call(select, 'TarjetaDebito');
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });

    await act(async () => {
      findButton('Confirmar pago').click();
    });

    expect(apiPost).toHaveBeenCalledWith('/api/v1/ventas/1/pagos', {
      MetodoPago: 3,
      Monto: 150,
    });
  });

  it('valida que el monto no supere el saldo pendiente sin llamar al backend', async () => {
    await renderDialog();

    await act(async () => {
      findButton('Registrar pago').click();
    });

    const input = document.body.querySelector('input[aria-label="Monto del pago"]') as HTMLInputElement;
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
      setter?.call(input, '999');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => {
      findButton('Confirmar pago').click();
    });

    expect(apiPost).not.toHaveBeenCalled();
    expect(text()).toMatch(/no puede superar el saldo pendiente/i);
  });

  it('muestra el error del backend al fallar el cobro', async () => {
    apiPost.mockRejectedValueOnce({
      response: { data: { message: 'No hay una caja abierta para agregar movimientos.' } },
    });
    await renderDialog();

    await act(async () => {
      findButton('Registrar pago').click();
    });
    await act(async () => {
      findButton('Confirmar pago').click();
    });

    expect(text()).toContain('No hay una caja abierta para agregar movimientos.');
  });
});
