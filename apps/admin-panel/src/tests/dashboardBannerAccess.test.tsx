// @ts-nocheck
/**
 * DashboardPage — casos de regresión del banner de portada:
 * fallback con degradado de marca, variantes del saludo, SuperAdmin sin
 * consultar el negocio, Gerente en solo lectura y quitar la portada.
 */
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';

const { mutate, negocioState, userState, negocioCalls } = vi.hoisted(() => ({
  mutate: vi.fn(),
  negocioCalls: [] as unknown[],
  negocioState: {
    bannerURL: null as string | null,
    logoURL: 'https://res.cloudinary.com/demo/image/upload/v1/productos/logo.png' as string | null,
  },
  userState: {
    user: { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' } as any,
  },
}));

vi.mock('@/hooks/useNegocio', () => ({
  useNegocio: (options: unknown) => {
    negocioCalls.push(options);
    return {
      data: {
        id: 1,
        nombre: 'Cerrajería Test',
        cuit: '20-12345678-9',
        direccion: 'Calle 123',
        logoURL: negocioState.logoURL,
        bannerURL: negocioState.bannerURL,
        estado: 'Activo',
        tipo: 'Cerrajeria',
        ingresosBrutos: 0,
        fechaInicioActividades: '2024-01-01',
        puntoDeVenta: 'PV1',
        telefono: '555',
        email: 'biz@test.com',
        condicionVentas: 'Contado',
        totalUsuarios: 1,
        totalProductos: 0,
      },
      isLoading: false,
      error: null,
    };
  },
  useUpdateNegocio: () => ({ mutate, isPending: false }),
}));

vi.mock('@/hooks/useDashboardData', () => ({
  useDashboardData: () => ({
    isLoading: false,
    isFetching: false,
    error: null,
    refetch: vi.fn(),
    canViewAdminData: false,
    dataUpdatedAt: Date.now(),
  }),
}));

vi.mock('@/stores/authStore', () => ({
  authStore: (selector: (state: unknown) => unknown) => selector({ user: userState.user }),
}));

vi.mock('react-router-dom', () => ({
  Link: ({ children }: { children?: unknown }) => <a>{children}</a>,
}));

vi.mock('@/components/dashboard/ResumenHoy', () => ({ ResumenHoy: () => null }));
vi.mock('@/components/dashboard/AlertasStockPanel', () => ({ AlertasStockPanel: () => null }));
vi.mock('@/components/dashboard/UltimasVentas', () => ({ UltimasVentas: () => null }));
import { DashboardPage } from '@/pages/dashboard/DashboardPage';

const BANNER_URL = 'https://res.cloudinary.com/demo/image/upload/v1/productos/portada.jpg';
const LOGO_URL = 'https://res.cloudinary.com/demo/image/upload/v1/productos/logo.png';

describe('Dashboard — banner de portada (casos de regresión)', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    negocioState.bannerURL = null;
    negocioState.logoURL = LOGO_URL;
    negocioCalls.length = 0;
    userState.user = { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' };
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root?.unmount());
    container.remove();
    document.body.innerHTML = '';
    vi.clearAllMocks();
  });

  async function renderDashboard() {
    await act(async () => {
      root?.render(<DashboardPage />);
    });
  }

  function buttonByText(text: string): HTMLButtonElement | undefined {
    return [...document.querySelectorAll('button')].find(
      (b) => (b.textContent ?? '').trim() === text
    ) as HTMLButtonElement | undefined;
  }

  it('sin portada muestra el degradado de marca y un único h1 Inicio', async () => {
    await renderDashboard();

    const fallback = container.querySelector('[data-testid="dashboard-banner-fallback"]');
    expect(fallback, 'fallback de portada').toBeTruthy();
    expect(fallback!.className).toContain('from-[#6A4B9F]');
    expect(fallback!.className).toContain('to-[#0F766E]');
    expect(container.querySelector('img[alt="Portada del negocio"]')).toBeNull();

    const headings = container.querySelectorAll('h1');
    expect(headings.length, 'un solo h1 (bloque de bienvenida reemplazado)').toBe(1);
    expect((headings[0].textContent ?? '').trim()).toBe('Inicio');

    const text = container.textContent ?? '';
    expect(text).toContain('Bienvenido, Ana \u2014 sistema de gestión');
    expect(text).toContain('Actualizado hace');
    expect(text).toContain('Actualizar');
  });

  it('sin nombre de usuario usa el saludo genérico', async () => {
    userState.user = { id: 1, nombre: '', apellido: '', email: 'x@test.com', rol: 'Dueño' };
    await renderDashboard();

    const text = container.textContent ?? '';
    expect(text).toContain('Bienvenido al sistema de gestión');
    expect(text).not.toContain('Bienvenido,');
  });

  it('SuperAdmin no pide el negocio y no puede editar la portada', async () => {
    userState.user = { id: 1, nombre: 'Root', apellido: '', email: 'root@test.com', rol: 'SuperAdmin' };
    await renderDashboard();

    expect(negocioCalls[negocioCalls.length - 1]).toEqual({ enabled: false });
    expect(buttonByText('Cambiar portada'), 'SuperAdmin sin botón').toBeUndefined();
    expect(container.querySelector('[data-testid="dashboard-banner-fallback"]')).toBeTruthy();
  });

  it('Gerente ve la portada pero no puede editarla', async () => {
    negocioState.bannerURL = BANNER_URL;
    userState.user = { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Gerente' };
    await renderDashboard();

    const img = container.querySelector('img[alt="Portada del negocio"]') as HTMLImageElement | null;
    expect(img, 'portada visible para Gerente').toBeTruthy();
    expect(img!.src).toBe(BANNER_URL);
    expect(buttonByText('Cambiar portada'), 'Gerente sin botón').toBeUndefined();
    expect(negocioCalls[negocioCalls.length - 1]).toEqual({ enabled: true });
  });

  it('el Dueño quita la portada: el payload limpia bannerURL y conserva logo y tipo', async () => {
    negocioState.bannerURL = BANNER_URL;
    await renderDashboard();

    await act(async () => {
      buttonByText('Cambiar portada')!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    const dialog = (document.querySelector('[role="dialog"]') as HTMLElement | null) ?? document.body;
    const removeButton = [...dialog.querySelectorAll('button')].find((b) =>
      (b.className ?? '').toString().includes('bg-destructive')
    ) as HTMLButtonElement | undefined;
    expect(removeButton, 'botón quitar portada').toBeTruthy();

    await act(async () => {
      removeButton!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
    expect(dialog.querySelector('img[alt="Vista previa de la portada"]')).toBeNull();

    await act(async () => {
      buttonByText('Guardar portada')!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(mutate).toHaveBeenCalledTimes(1);
    const payload = mutate.mock.calls[0][0];
    expect(payload.bannerURL).toBeNull();
    expect(payload.logoURL).toBe(LOGO_URL);
    expect(payload.tipo).toBe(0);
    expect(payload.nombre).toBe('Cerrajería Test');
    expect(payload.telefono).toBe('555');
  });
});
