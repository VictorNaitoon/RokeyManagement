// @ts-nocheck
/**
 * DashboardPage — punto de enfoque de la portada: la imagen se recorta con
 * object-position, el editor del diálogo permite arrastrar y centrar, y el
 * guardado envía bannerPositionX/Y en el PUT del negocio.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';

const { mutate, negocioState, userState } = vi.hoisted(() => ({
  mutate: vi.fn(),
  negocioState: {
    bannerURL: null as string | null,
    bannerPositionX: 50,
    bannerPositionY: 50,
  },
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
      bannerPositionX: negocioState.bannerPositionX,
      bannerPositionY: negocioState.bannerPositionY,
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

describe('Dashboard — punto de enfoque de la portada', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    negocioState.bannerURL = BANNER_URL;
    negocioState.bannerPositionX = 50;
    negocioState.bannerPositionY = 50;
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

  async function openDialog() {
    await act(async () => {
      buttonByText('Cambiar portada')!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
  }

  function focusFrame(): HTMLDivElement {
    const frame = document.querySelector('[data-testid="banner-focus-frame"]') as HTMLDivElement | null;
    expect(frame, 'editor de encuadre').toBeTruthy();
    return frame!;
  }

  function focusImage(): HTMLImageElement {
    const img = document.querySelector('img[alt="Vista previa del encuadre"]') as HTMLImageElement | null;
    expect(img, 'imagen del editor').toBeTruthy();
    return img!;
  }

  function mockFrameGeometry(frame: HTMLDivElement) {
    vi.spyOn(frame, 'getBoundingClientRect').mockReturnValue({
      width: 600,
      height: 200,
      top: 0,
      left: 0,
      right: 600,
      bottom: 200,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    } as DOMRect);
    Object.defineProperty(focusImage(), 'naturalWidth', { value: 600, configurable: true });
    Object.defineProperty(focusImage(), 'naturalHeight', { value: 600, configurable: true });
  }

  function drag(frame: HTMLDivElement, deltaY: number) {
    act(() => {
      frame.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true, clientX: 300, clientY: 100 }));
    });
    act(() => {
      frame.dispatchEvent(
        new MouseEvent('pointermove', { bubbles: true, clientX: 300, clientY: 100 + deltaY })
      );
    });
    act(() => {
      frame.dispatchEvent(new MouseEvent('pointerup', { bubbles: true, clientX: 300, clientY: 100 + deltaY }));
    });
  }

  it('renderiza la portada con el punto de enfoque guardado', async () => {
    negocioState.bannerPositionX = 20;
    negocioState.bannerPositionY = 80;
    await renderDashboard();

    const img = container.querySelector('img[alt="Portada del negocio"]') as HTMLImageElement | null;
    expect(img, 'portada').toBeTruthy();
    expect(img!.style.objectPosition).toBe('20% 80%');
  });

  it('arrastra la imagen en el editor y guarda las posiciones', async () => {
    await renderDashboard();
    await openDialog();

    const frame = focusFrame();
    mockFrameGeometry(frame);
    // Imagen cuadrada 600x600 en marco 600x200: sobra 400px vertical.
    // Arrastrar 100px hacia abajo baja el enfoque de 50% a 25%.
    drag(frame, 100);

    expect(focusImage().style.objectPosition).toBe('50% 25%');

    await act(async () => {
      buttonByText('Guardar portada')!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(mutate).toHaveBeenCalledTimes(1);
    const payload = mutate.mock.calls[0][0];
    expect(payload.bannerURL).toBe(BANNER_URL);
    expect(payload.bannerPositionX).toBe(50);
    expect(payload.bannerPositionY).toBe(25);
  });

  it('"Centrar" resetea el encuadre a 50/50', async () => {
    negocioState.bannerPositionX = 20;
    negocioState.bannerPositionY = 80;
    await renderDashboard();
    await openDialog();

    expect(focusImage().style.objectPosition).toBe('20% 80%');

    await act(async () => {
      buttonByText('Centrar')!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });

    expect(focusImage().style.objectPosition).toBe('50% 50%');
  });
});
