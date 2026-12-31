// @ts-nocheck
/**
 * POS (CrearVentaPage): servicios visibles en el selector de productos y
 * etiquetas legibles (no el id) en los selects de categoría y cliente.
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

// Mock de Select con la misma resolución de etiqueta que Base UI:
// sin `items`, SelectValue muestra el valor crudo (id); con `items`, la etiqueta.
vi.mock('@/components/ui/select', async () => {
  const React = await import('react');
  const SelectContext = React.createContext({ value: '', items: undefined });
  const SelectContent = ({ children }: any) => <>{children}</>;
  SelectContent.__selectContent = true;
  return {
    Select: ({ value, onValueChange, items, children }: any) => {
      const content: any[] = [];
      const trigger: any[] = [];
      React.Children.forEach(children, (child: any) => {
        if (child?.type?.__selectContent) content.push(child);
        else trigger.push(child);
      });
      return (
        <SelectContext.Provider value={{ value: value == null ? '' : String(value), items }}>
          <div>
            {trigger}
            <select value={value ?? ''} onChange={(e) => onValueChange?.(e.target.value)}>
              {content}
            </select>
          </div>
        </SelectContext.Provider>
      );
    },
    SelectTrigger: ({ children }: any) => <>{children}</>,
    SelectValue: ({ placeholder }: any) => {
      const { value, items } = React.useContext(SelectContext);
      let label = placeholder ?? '';
      if (value) {
        if (items && typeof items === 'object') {
          label = Array.isArray(items)
            ? items.find((i: any) => String(i.value) === value)?.label ?? value
            : items[value] ?? value;
        } else {
          label = value;
        }
      }
      return (
        <span data-testid="select-value" data-value={value}>
          {label}
        </span>
      );
    },
    SelectContent,
    SelectItem: ({ value, children }: any) => <option value={value}>{children}</option>,
  };
});

import { CrearVentaPage } from '@/pages/ventas/CrearVentaPage';

const PRODUCTOS = [
  { id: 1, nombre: 'Cerradura Test', precioVenta: 200, stockActual: 10, stockMinimo: 1, esServicio: false, activo: true, idCategoria: 1 },
  { id: 2, nombre: 'Cambio de combinación', precioVenta: 150, stockActual: 0, stockMinimo: 0, esServicio: true, activo: true, idCategoria: 2 },
  { id: 3, nombre: 'Producto agotado', precioVenta: 50, stockActual: 0, stockMinimo: 1, esServicio: false, activo: true, idCategoria: 1 },
  { id: 4, nombre: 'Apertura de puerta', precioVenta: 300, stockActual: 1, stockMinimo: 0, esServicio: true, activo: true, idCategoria: 2 },
];

const CATEGORIAS = [
  { id: 1, nombre: 'Cerrajería', activo: true },
  { id: 2, nombre: 'Servicios', activo: true },
];

const CLIENTES = [
  { id: 7, nombre: 'Juan', apellido: 'Pérez', email: 'juan@test.com', permiteFiado: false, limiteCredito: null, activo: true },
];

describe('CrearVentaPage — servicios visibles y etiquetas en Select', () => {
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
      const loaded =
        [...container.querySelectorAll('button')].some((b) => b.textContent?.includes('Cerradura Test')) &&
        [...container.querySelectorAll('option')].some((o) => o.value === '2');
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

  function findSelectWithOption(value: string): HTMLSelectElement {
    const selects = [...container.querySelectorAll('select')];
    const match = selects.find((s) => [...s.options].some((o) => o.value === value));
    if (!match) throw new Error(`No se encontró select con opción ${value}`);
    return match as HTMLSelectElement;
  }

  async function chooseOption(value: string) {
    const select = findSelectWithOption(value);
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')?.set;
      setter?.call(select, value);
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
  }

  function selectedLabel(value: string): string | undefined {
    const span = container.querySelector(`[data-testid="select-value"][data-value="${value}"]`);
    return span?.textContent?.trim();
  }

  it('muestra servicios aunque tengan stock 0 y no limita su cantidad por stock', async () => {
    await renderPage();

    // Servicio con stock 0: debe aparecer igual.
    const serviceZeroStock = findProductButton('Cambio de combinación');
    expect(serviceZeroStock).toBeTruthy();
    expect(serviceZeroStock?.textContent).not.toContain('Stock:');
    expect(serviceZeroStock?.textContent).toContain('Servicio');

    // Producto no-servicio agotado: sigue oculto.
    expect(findProductButton('Producto agotado')).toBeUndefined();

    // Servicio con stock 1: se puede agregar más de una unidad (sin tope de stock).
    const serviceWithStock = findProductButton('Apertura de puerta');
    expect(serviceWithStock).toBeTruthy();
    await act(async () => {
      serviceWithStock?.click();
    });
    await act(async () => {
      serviceWithStock?.click();
    });

    const cantidadInput = container.querySelector('input[aria-label="Cantidad"]') as HTMLInputElement | null;
    expect(cantidadInput?.value).toBe('2');

    // El detalle muestra "Servicio" en vez de "Stock: 0".
    const detailText = container.textContent ?? '';
    expect(detailText).toContain('Servicio');
  });

  it('el filtro de categoría muestra el nombre de la categoría y no el id', async () => {
    await renderPage();

    await chooseOption('2');

    expect(selectedLabel('2')).toBe('Servicios');
  });

  it('el select de cliente muestra nombre y apellido y no el id', async () => {
    await renderPage();

    await chooseOption('7');

    expect(selectedLabel('7')).toBe('Juan Pérez');
  });
});
