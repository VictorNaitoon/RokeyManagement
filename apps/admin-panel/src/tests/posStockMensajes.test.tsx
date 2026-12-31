// @ts-nocheck
/**
 * POS (CrearVentaPage): avisos de stock al agregar cantidades en una venta.
 * - Si la cantidad supera el stock del producto, aparece un aviso debajo de la
 *   cantidad y no se permite registrar la venta.
 * - Si se intenta agregar otra unidad sin stock restante, se avisa que no queda stock.
 * - Los servicios siguen sin tope de stock.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';

const { apiGet, apiPost, navigateMock, toastWarning } = vi.hoisted(() => ({
  apiGet: vi.fn(),
  apiPost: vi.fn(),
  navigateMock: vi.fn(),
  toastWarning: vi.fn(),
}));

vi.mock('@/lib/api/axios', () => ({
  api: { get: apiGet, post: apiPost, put: vi.fn(), delete: vi.fn() },
}));

vi.mock('sonner', () => ({
  toast: { success: vi.fn(), error: vi.fn(), warning: toastWarning },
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

const PRODUCTOS = [
  { id: 1, nombre: 'Cerradura Test', precioVenta: 200, stockActual: 1, stockMinimo: 1, esServicio: false, activo: true, idCategoria: 1 },
  { id: 2, nombre: 'Apertura de puerta', precioVenta: 300, stockActual: 1, stockMinimo: 0, esServicio: true, activo: true, idCategoria: 2 },
];

const CATEGORIAS = [
  { id: 1, nombre: 'Cerrajería', activo: true },
  { id: 2, nombre: 'Servicios', activo: true },
];

const CLIENTES = [
  { id: 7, nombre: 'Juan', apellido: 'Pérez', email: 'juan@test.com', permiteFiado: true, limiteCredito: 1000, activo: true },
];

describe('CrearVentaPage — avisos de stock al vender', () => {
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
        return { data: { productos: PRODUCTOS, total: PRODUCTOS.length } };
      }
      if (url === '/api/v1/Categoria') {
        return { data: { categorias: CATEGORIAS, total: CATEGORIAS.length } };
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
      const loaded = [...container.querySelectorAll('button')].some((b) =>
        b.textContent?.includes('Cerradura Test')
      );
      if (loaded) break;
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 10));
      });
    }
  }

  function findProductButton(nombre: string): HTMLButtonElement | undefined {
    return [...container.querySelectorAll('button')].find((b) =>
      b.textContent?.includes(nombre)
    ) as HTMLButtonElement | undefined;
  }

  async function addProducto(nombre: string) {
    const button = findProductButton(nombre);
    if (!button) throw new Error(`Producto no renderizado: ${nombre}`);
    await act(async () => {
      button.click();
    });
  }

  async function selectClienteFiado() {
    const select = [...container.querySelectorAll('select')].find((s) =>
      [...s.options].some((o) => o.value === '7')
    ) as HTMLSelectElement | undefined;
    if (!select) throw new Error('Select de cliente no encontrado');
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')?.set;
      setter?.call(select, '7');
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
  }

  async function setCantidad(value: string) {
    const input = container.querySelector('input[aria-label="Cantidad"]') as HTMLInputElement | null;
    if (!input) throw new Error('Input de cantidad no encontrado');
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
      setter?.call(input, value);
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
  }

  function getCantidadInput(): HTMLInputElement {
    const input = container.querySelector('input[aria-label="Cantidad"]') as HTMLInputElement | null;
    if (!input) throw new Error('Input de cantidad no encontrado');
    return input;
  }

  function getSubmitButton(): HTMLButtonElement {
    const button = container.querySelector('button[type="submit"]') as HTMLButtonElement | null;
    if (!button) throw new Error('Botón de submit no encontrado');
    return button;
  }

  async function submitForm() {
    const form = container.querySelector('form');
    if (!form) throw new Error('Formulario no encontrado');
    await act(async () => {
      form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    });
  }

  it('muestra aviso debajo de la cantidad si se supera el stock y bloquea registrar la venta', async () => {
    await renderPage();
    await addProducto('Cerradura Test');
    // Cliente habilitado para fiado: el cobro es válido con cualquier total,
    // así el único motivo para bloquear el submit es el stock.
    await selectClienteFiado();

    expect(container.querySelector('[data-testid="pos-cobro-error"]')).toBeNull();
    expect(getSubmitButton().disabled).toBe(false);
    expect(container.querySelector('[data-testid="pos-stock-error"]')).toBeNull();

    await setCantidad('2');

    const aviso = container.querySelector('[data-testid="pos-stock-error"]');
    expect(aviso?.textContent).toMatch(/no hay stock suficiente/i);
    expect(aviso?.textContent).toContain('disponible: 1');
    expect(getCantidadInput().getAttribute('aria-invalid')).toBe('true');
    expect(getCantidadInput().getAttribute('aria-describedby')).toBe(aviso?.id);
    expect(container.querySelector('[data-testid="pos-cobro-error"]')).toBeNull();
    expect(getSubmitButton().disabled).toBe(true);

    await submitForm();
    expect(apiPost).not.toHaveBeenCalled();

    // Al volver a una cantidad válida, el aviso desaparece y se puede registrar.
    await setCantidad('1');
    expect(container.querySelector('[data-testid="pos-stock-error"]')).toBeNull();
    expect(getCantidadInput().getAttribute('aria-invalid')).not.toBe('true');
    expect(getSubmitButton().disabled).toBe(false);
  });

  it('al agregar otra unidad sin stock restante avisa que no queda stock y no incrementa', async () => {
    await renderPage();
    await addProducto('Cerradura Test');

    expect(getCantidadInput().value).toBe('1');

    await addProducto('Cerradura Test');

    expect(getCantidadInput().value).toBe('1');
    expect(toastWarning).toHaveBeenCalledWith(
      expect.stringMatching(/no queda m[aá]s stock de cerradura test.*stock actual: 1/i)
    );
  });

  it('los servicios no muestran aviso de stock ni se limitan por stock', async () => {
    await renderPage();
    await addProducto('Apertura de puerta');
    await selectClienteFiado();

    await setCantidad('2');

    expect(getCantidadInput().value).toBe('2');
    expect(container.querySelector('[data-testid="pos-stock-error"]')).toBeNull();
    expect(getCantidadInput().getAttribute('aria-invalid')).not.toBe('true');
    expect(getSubmitButton().disabled).toBe(false);
  });
});
