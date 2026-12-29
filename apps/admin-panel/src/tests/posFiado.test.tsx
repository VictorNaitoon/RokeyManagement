// @ts-nocheck
/**
 * POS (CrearVentaPage): selección de cliente y venta a fiado con pago parcial.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';

const { apiGet, apiPost, navigateMock } = vi.hoisted(() => ({
  apiGet: vi.fn(),
  apiPost: vi.fn(),
  navigateMock: vi.fn(),
}));

vi.mock('@/lib/api/axios', () => ({
  api: { get: apiGet, post: apiPost, put: vi.fn(), delete: vi.fn() },
}));

vi.mock('sonner', () => ({
  toast: { success: vi.fn(), error: vi.fn(), warning: vi.fn() },
}));

vi.mock('react-router-dom', () => ({
  useNavigate: () => navigateMock,
  Link: ({ children }: { children?: unknown }) => <a>{children}</a>,
}));

// Select nativo para poder operar el formulario en jsdom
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

import { CrearVentaPage } from '@/pages/ventas/CrearVentaPage';

const CLIENTES = [
  { id: 2, nombre: 'Juan', apellido: 'Pérez', email: 'juan@test.com', permiteFiado: true, limiteCredito: 1000, activo: true },
  { id: 3, nombre: 'Cliente', apellido: 'Común', email: 'comun@test.com', permiteFiado: false, limiteCredito: null, activo: true },
];

describe('CrearVentaPage — fiado con pago parcial', () => {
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
      if (url === '/api/v1/Producto') {
        return {
          data: {
            productos: [
              {
                id: 1,
                nombre: 'Cerradura Test',
                precioVenta: 200,
                stockActual: 10,
                stockMinimo: 1,
                esServicio: false,
                activo: true,
                idCategoria: 1,
              },
            ],
            total: 1,
          },
        };
      }
      if (url === '/api/v1/Categoria') {
        return { data: { categorias: [], total: 0 } };
      }
      if (url === '/api/v1/clientes') {
        return { data: CLIENTES };
      }
      throw new Error(`URL inesperada: ${url}`);
    });
    apiPost.mockResolvedValue({ data: { id: 99 } });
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
          <CrearVentaPage />
        </QueryClientProvider>
      );
    });
    for (let i = 0; i < 50; i += 1) {
      const button = [...container.querySelectorAll('button')].find((b) =>
        b.textContent?.includes('Cerradura Test')
      );
      if (button) break;
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 10));
      });
    }
  }

  function findSelectWithOption(value: string): HTMLSelectElement {
    const selects = [...container.querySelectorAll('select')];
    const match = selects.find((s) => [...s.options].some((o) => o.value === value));
    if (!match) throw new Error(`No se encontró select con opción ${value}`);
    return match as HTMLSelectElement;
  }

  async function addProducto() {
    const button = [...container.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Cerradura Test')
    );
    if (!button) throw new Error('Producto no renderizado');
    await act(async () => {
      button.click();
    });
  }

  async function selectCliente(id: string) {
    const select = findSelectWithOption(id);
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')?.set;
      setter?.call(select, id);
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
  }

  async function clickAgregarPago() {
    const button = [...container.querySelectorAll('button')].find((b) =>
      b.textContent?.includes('Agregar Pago')
    );
    if (!button) throw new Error('Botón Agregar Pago no encontrado');
    await act(async () => {
      button.click();
    });
  }

  async function setPaymentAmount(value: string) {
    const input = container.querySelector('input[aria-label="Monto del pago"]') as HTMLInputElement;
    if (!input) throw new Error('Input de monto no encontrado');
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
      setter?.call(input, value);
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
  }

  async function submitForm() {
    const form = container.querySelector('form');
    if (!form) throw new Error('Formulario no encontrado');
    await act(async () => {
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
  }

  function getSubmitButton(): HTMLButtonElement {
    const button = [...container.querySelectorAll('button[type="submit"]')][0];
    if (!button) throw new Error('Botón de submit no encontrado');
    return button as HTMLButtonElement;
  }

  it('permite registrar una venta 100% fiada con cliente habilitado y envía idCliente', async () => {
    await renderPage();
    await addProducto();
    await selectCliente('2');

    const saldoFiado = container.querySelector('[data-testid="pos-saldo-fiado"]');
    expect(saldoFiado?.textContent).toContain('$200.00');
    expect(container.querySelector('[data-testid="pos-cobro-error"]')).toBeNull();

    await submitForm();

    expect(apiPost).toHaveBeenCalledWith(
      '/api/v1/ventas',
      expect.objectContaining({
        idCliente: 2,
        pagos: [],
        detalles: [expect.objectContaining({ IdProducto: 1, Cantidad: 1, PrecioUnitario: 200 })],
      })
    );
    expect(navigateMock).toHaveBeenCalledWith('/ventas');
  });

  it('con seña parcial y cliente habilitado muestra el saldo fiado restante', async () => {
    await renderPage();
    await addProducto();
    await selectCliente('2');
    await clickAgregarPago();
    await setPaymentAmount('50');

    const saldoFiado = container.querySelector('[data-testid="pos-saldo-fiado"]');
    expect(saldoFiado?.textContent).toContain('$150.00');
    expect(getSubmitButton().disabled).toBe(false);

    await submitForm();

    expect(apiPost).toHaveBeenCalledWith(
      '/api/v1/ventas',
      expect.objectContaining({
        idCliente: 2,
        pagos: [expect.objectContaining({ MetodoPago: 1, Monto: 50 })],
      })
    );
  });

  it('sin cliente habilitado y con saldo pendiente bloquea el submit y muestra error', async () => {
    await renderPage();
    await addProducto();
    await clickAgregarPago();
    await setPaymentAmount('50');

    const error = container.querySelector('[data-testid="pos-cobro-error"]');
    expect(error?.textContent).toMatch(/cliente habilitado para fiado/i);
    expect(getSubmitButton().disabled).toBe(true);

    await submitForm();
    expect(apiPost).not.toHaveBeenCalled();
  });

  it('cliente que no permite fiado muestra error con saldo pendiente', async () => {
    await renderPage();
    await addProducto();
    await selectCliente('3');
    await clickAgregarPago();
    await setPaymentAmount('50');

    const error = container.querySelector('[data-testid="pos-cobro-error"]');
    expect(error?.textContent).toMatch(/no permite fiado/i);
    expect(getSubmitButton().disabled).toBe(true);
  });

  it('rechaza pagos que superan el total', async () => {
    await renderPage();
    await addProducto();
    await selectCliente('2');
    await clickAgregarPago();
    await setPaymentAmount('250');

    const error = container.querySelector('[data-testid="pos-cobro-error"]');
    expect(error?.textContent).toMatch(/superar el total/i);
    expect(getSubmitButton().disabled).toBe(true);
  });

  it('con pago completo no exige cliente y mapea MercadoPago', async () => {
    await renderPage();
    await addProducto();
    await clickAgregarPago();

    const metodoSelect = findSelectWithOption('MercadoPago');
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')?.set;
      setter?.call(metodoSelect, 'MercadoPago');
      metodoSelect.dispatchEvent(new Event('change', { bubbles: true }));
    });

    expect(container.querySelector('[data-testid="pos-cobro-error"]')).toBeNull();
    expect(getSubmitButton().disabled).toBe(false);

    await submitForm();

    expect(apiPost).toHaveBeenCalledWith(
      '/api/v1/ventas',
      expect.objectContaining({
        pagos: [expect.objectContaining({ MetodoPago: 5, Monto: 200 })],
      })
    );
  });
});
