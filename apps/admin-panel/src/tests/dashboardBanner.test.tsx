// @ts-nocheck
/**
 * DashboardPage — banner de portada: reemplaza el bloque de bienvenida,
 * muestra BannerURL del negocio (o el degradado por defecto) y solo el
 * Dueño puede cambiar la portada.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';

const { mutate, refetch, negocioState, userState } = vi.hoisted(() => ({
  mutate: vi.fn(),
  refetch: vi.fn(),
  negocioState: { bannerURL: null as string | null },
  userState: {
    user: { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' },
  },
}));

vi.mock('@/hooks/useNegocio', () => ({
  useNegocio: () => ({
    data: {
      id: 1,
      nombre: 'Cerrajería Test',
      cuit: '20-12345678-9',
      direccion: 'Calle 123',
      logoURL: null,
      bannerURL: negocioState.bannerURL,
      estado: 'Activo',
      tipo: 'Cerrajeria',
      ingresosBrutos: 0,
      fechaInicioActividades: '2024-01-01',
      puntoDeVenta: null,
      telefono: '123',
      email: null,
      condicionVentas: null,
      totalUsuarios: 1,
      totalProductos: 0,
    },
    isLoading: false,
    error: null,
  }),
  useUpdateNegocio: () => ({ mutate, isPending: false }),
}));

vi.mock('@/hooks/useDashboardData', () => ({
  useDashboardData: () => ({
    isLoading: false,
    isFetching: false,
    error: null,
    refetch,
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
const UPLOADED_URL = 'https://res.cloudinary.com/demo/image/upload/v1/productos/portada-nueva.jpg';

describe('Dashboard — banner de portada', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    negocioState.bannerURL = null;
    userState.user = { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' };
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    (window as unknown as { cloudinary: unknown }).cloudinary = {
      createUploadWidget: vi.fn(() => ({ open: vi.fn(), close: vi.fn() })),
    };
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({ ok: true, json: async () => ({ secure_url: UPLOADED_URL }) }))
    );
  });

  afterEach(() => {
    act(() => root?.unmount());
    container.remove();
    document.body.innerHTML = '';
    delete (window as unknown as { cloudinary?: unknown }).cloudinary;
    vi.unstubAllGlobals();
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

  it('muestra la portada cargada del negocio con el saludo superpuesto', async () => {
    negocioState.bannerURL = BANNER_URL;
    await renderDashboard();

    const banner = container.querySelector('section[aria-label="Portada del negocio"]');
    expect(banner, 'banner de portada').toBeTruthy();

    const img = container.querySelector('img[alt="Portada del negocio"]') as HTMLImageElement | null;
    expect(img, 'imagen de portada').toBeTruthy();
    expect(img!.src).toBe(BANNER_URL);

    const text = container.textContent ?? '';
    expect(text).toContain('Inicio');
    expect(text).toContain('Bienvenido, Ana');
    expect(text).toContain('Actualizado hace');
    expect(text).toContain('Actualizar');
  });

  it('sin portada muestra el banner por defecto con el saludo', async () => {
    await renderDashboard();

    expect(container.querySelector('section[aria-label="Portada del negocio"]')).toBeTruthy();
    expect(container.querySelector('img[alt="Portada del negocio"]')).toBeNull();
    expect(container.textContent ?? '').toContain('Bienvenido, Ana');
  });

  it('no muestra "Cambiar portada" para Gerente ni Empleado', async () => {
    for (const rol of ['Gerente', 'Empleado']) {
      userState.user = { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol };
      await renderDashboard();
      expect(buttonByText('Cambiar portada'), `sin botón para ${rol}`).toBeUndefined();
      expect(container.textContent ?? '').toContain('Bienvenido, Ana');
    }
  });

  it('el Dueño sube una portada desde el banner y se guarda en bannerURL', async () => {
    await renderDashboard();

    const openButton = buttonByText('Cambiar portada');
    expect(openButton, 'botón Cambiar portada').toBeTruthy();
    await act(async () => {
      openButton!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(document.body.textContent ?? '').toContain('Portada del dashboard');

    const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement | null;
    expect(fileInput, 'input de archivo de la portada').toBeTruthy();

    const file = new File(['fake-image'], 'portada.jpg', { type: 'image/jpeg' });
    Object.defineProperty(fileInput!, 'files', { value: [file], configurable: true });
    await act(async () => {
      fileInput!.dispatchEvent(new Event('change', { bubbles: true }));
    });

    const preview = document.querySelector('img[alt="Vista previa de la portada"]') as HTMLImageElement | null;
    expect(preview?.src).toBe(UPLOADED_URL);

    const saveButton = buttonByText('Guardar portada');
    expect(saveButton, 'botón Guardar portada').toBeTruthy();
    await act(async () => {
      saveButton!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(mutate).toHaveBeenCalledTimes(1);
    expect(mutate.mock.calls[0][0]).toEqual(
      expect.objectContaining({
        nombre: 'Cerrajería Test',
        cuit: '20-12345678-9',
        direccion: 'Calle 123',
        tipo: 0,
        bannerURL: UPLOADED_URL,
      })
    );
  });
});
