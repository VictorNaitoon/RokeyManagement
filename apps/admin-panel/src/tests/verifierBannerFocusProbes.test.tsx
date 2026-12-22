// @ts-nocheck
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';

const { mutate, negocioState, userState, negocioCalls } = vi.hoisted(() => ({
  mutate: vi.fn(),
  negocioState: { bannerURL: null as string | null, bannerPositionX: 50, bannerPositionY: 50 },
  userState: { user: { id: 1, nombre: 'Ana', apellido: 'P', email: 'a@t.com', rol: 'Due\u00f1o' } },
  negocioCalls: [] as unknown[],
}));

// Stable identity: Settings' useEffect depends on the negocio object.
const negocioData = {
  id: 1, nombre: 'N', cuit: '20-1-9', direccion: 'D', logoURL: null,
  get bannerURL() { return negocioState.bannerURL; },
  get bannerPositionX() { return negocioState.bannerPositionX; },
  get bannerPositionY() { return negocioState.bannerPositionY; },
  estado: 'Activo', tipo: 'Cerrajeria', ingresosBrutos: 0,
  fechaInicioActividades: '2024-01-01', puntoDeVenta: null, telefono: null,
  email: null, condicionVentas: null, totalUsuarios: 1, totalProductos: 0,
};

vi.mock('@/hooks/useNegocio', () => ({
  useNegocio: (opts: unknown) => {
    negocioCalls.push(opts);
    return { data: negocioData, isLoading: false, error: null };
  },
  useUpdateNegocio: () => ({ mutate, isPending: false }),
}));

vi.mock('@/hooks/useUsuarios', () => ({
  useUsuarios: () => ({ data: [], isLoading: false }),
  useCreateUsuario: () => ({ mutate: vi.fn(), isPending: false }),
  useUpdateUsuario: () => ({ mutate: vi.fn() }),
  useDeleteUsuario: () => ({ mutate: vi.fn() }),
  useCambiarPassword: () => ({ mutate: vi.fn(), isPending: false }),
  useUpdatePerfil: () => ({ mutate: vi.fn(), isPending: false }),
}));

vi.mock('@/hooks/useDashboardData', () => ({
  useDashboardData: () => ({
    isLoading: false, isFetching: false, error: null, refetch: vi.fn(),
    canViewAdminData: false, dataUpdatedAt: Date.now(),
  }),
}));

vi.mock('@/stores/authStore', () => ({
  authStore: (selector: (s: unknown) => unknown) => selector({ user: userState.user }),
}));

vi.mock('react-router-dom', () => ({ Link: ({ children }: any) => <a>{children}</a> }));
vi.mock('@/components/dashboard/ResumenHoy', () => ({ ResumenHoy: () => null }));
vi.mock('@/components/dashboard/AlertasStockPanel', () => ({ AlertasStockPanel: () => null }));
vi.mock('@/components/dashboard/UltimasVentas', () => ({ UltimasVentas: () => null }));
vi.mock('@/components/ui/select', () => ({
  Select: ({ children }: any) => <div>{children}</div>,
  SelectTrigger: ({ children }: any) => <div>{children}</div>,
  SelectValue: () => null,
  SelectContent: ({ children }: any) => <div>{children}</div>,
  SelectItem: ({ children }: any) => <div>{children}</div>,
}));

import { DashboardPage } from '@/pages/dashboard/DashboardPage';
import { SettingsPage } from '@/pages/settings/SettingsPage';

const BANNER = 'https://res.cloudinary.com/demo/image/upload/v1/productos/portada.jpg';

describe('verifier probes - banner focus', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as any).IS_REACT_ACT_ENVIRONMENT = true;
    negocioState.bannerURL = BANNER;
    negocioState.bannerPositionX = 50;
    negocioState.bannerPositionY = 50;
    userState.user = { id: 1, nombre: 'Ana', apellido: 'P', email: 'a@t.com', rol: 'Due\u00f1o' };
    negocioCalls.length = 0;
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

  async function render(ui: React.ReactElement) {
    await act(async () => { root?.render(ui); });
  }
  function button(text: string) {
    return [...document.querySelectorAll('button')].find((b) => (b.textContent ?? '').trim() === text) as HTMLButtonElement | undefined;
  }
  async function openDialog() {
    await act(async () => { button('Cambiar portada')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
  }
  function frame() { return document.querySelector('[data-testid="banner-focus-frame"]') as HTMLDivElement; }
  function focusImg() { return document.querySelector('img[alt="Vista previa del encuadre"]') as HTMLImageElement; }
  function geometry(w: number, h: number, nw: number, nh: number) {
    vi.spyOn(frame(), 'getBoundingClientRect').mockReturnValue({
      width: w, height: h, top: 0, left: 0, right: w, bottom: h, x: 0, y: 0, toJSON: () => ({}),
    } as DOMRect);
    if (nw > 0) Object.defineProperty(focusImg(), 'naturalWidth', { value: nw, configurable: true });
    if (nh > 0) Object.defineProperty(focusImg(), 'naturalHeight', { value: nh, configurable: true });
  }
  function drag(dx: number, dy: number) {
    act(() => { frame().dispatchEvent(new MouseEvent('pointerdown', { bubbles: true, clientX: 300, clientY: 100 })); });
    act(() => { frame().dispatchEvent(new MouseEvent('pointermove', { bubbles: true, clientX: 300 + dx, clientY: 100 + dy })); });
    act(() => { frame().dispatchEvent(new MouseEvent('pointerup', { bubbles: true, clientX: 300 + dx, clientY: 100 + dy })); });
  }
  function key(k: string, shift = false) {
    act(() => { frame().dispatchEvent(new KeyboardEvent('keydown', { key: k, shiftKey: shift, bubbles: true })); });
  }

  it('square image: vertical drag both directions, horizontal drag is a no-op', async () => {
    await render(<DashboardPage />);
    await openDialog();
    geometry(600, 200, 600, 600);
    drag(0, 100);
    expect(focusImg().style.objectPosition).toBe('50% 25%');
    act(() => { button('Centrar')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    drag(0, -100);
    expect(focusImg().style.objectPosition).toBe('50% 75%');
    drag(100, 0);
    expect(focusImg().style.objectPosition).toBe('50% 75%');
  });

  it('wide image: horizontal drag direction and vertical no-op', async () => {
    await render(<DashboardPage />);
    await openDialog();
    geometry(600, 200, 1200, 300);
    drag(100, 0);
    expect(focusImg().style.objectPosition).toBe('0% 50%');
    act(() => { button('Centrar')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    drag(-100, 0);
    expect(focusImg().style.objectPosition).toBe('100% 50%');
    drag(0, 100);
    expect(focusImg().style.objectPosition).toBe('100% 50%');
  });

  it('fallback before image load assumes square and maps drag', async () => {
    await render(<DashboardPage />);
    await openDialog();
    geometry(600, 200, 0, 0);
    drag(0, 100);
    expect(focusImg().style.objectPosition).toBe('50% 25%');
  });

  it('arrow keys step 5 (shift 1) and clamp to 0-100', async () => {
    await render(<DashboardPage />);
    await openDialog();
    geometry(600, 200, 600, 600);
    key('ArrowLeft');
    expect(focusImg().style.objectPosition).toBe('45% 50%');
    key('ArrowLeft', true);
    expect(focusImg().style.objectPosition).toBe('44% 50%');
    key('ArrowRight', true);
    expect(focusImg().style.objectPosition).toBe('45% 50%');
    key('ArrowDown');
    expect(focusImg().style.objectPosition).toBe('45% 55%');
    negocioState.bannerPositionX = 0;
    negocioState.bannerPositionY = 100;
    await act(async () => { button('Centrar')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    act(() => { button('Cambiar portada')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    key('ArrowLeft');
    key('ArrowDown');
    expect(focusImg().style.objectPosition).toBe('0% 100%');
  });

  it('Centrar after drag resets to 50/50 and payload sends 50/50', async () => {
    await render(<DashboardPage />);
    await openDialog();
    geometry(600, 200, 600, 600);
    drag(0, 100);
    act(() => { button('Centrar')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    expect(focusImg().style.objectPosition).toBe('50% 50%');
    await act(async () => { button('Guardar portada')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    const payload = mutate.mock.calls[0][0];
    expect(payload.bannerURL).toBe(BANNER);
    expect(payload.bannerPositionX).toBe(50);
    expect(payload.bannerPositionY).toBe(50);
  });

  it('Gerente has no editor; SuperAdmin never queries the negocio', async () => {
    userState.user = { id: 2, nombre: 'G', apellido: 'G', email: 'g@t.com', rol: 'Gerente' };
    await render(<DashboardPage />);
    expect(button('Cambiar portada')).toBeUndefined();
    expect(document.querySelector('[data-testid="banner-focus-frame"]')).toBeNull();
    expect(negocioCalls[0]).toEqual({ enabled: true });
    negocioCalls.length = 0;
    userState.user = { id: 3, nombre: 'S', apellido: 'S', email: 's@t.com', rol: 'SuperAdmin' };
    await act(async () => { root?.render(<DashboardPage />); });
    expect(negocioCalls[0]).toEqual({ enabled: false });
    expect(button('Cambiar portada')).toBeUndefined();
  });

  it('Settings preview reflects saved focus and has no editor', async () => {
    (window as any).cloudinary = { createUploadWidget: vi.fn(() => ({ open: vi.fn(), close: vi.fn() })) };
    negocioState.bannerPositionX = 20;
    negocioState.bannerPositionY = 80;
    await render(<SettingsPage />);
    await act(async () => { button('Mi Negocio')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    const preview = document.querySelector('img[alt="Portada del negocio"]') as HTMLImageElement;
    expect(preview.style.objectPosition).toBe('20% 80%');
    expect(document.querySelector('[data-testid="banner-focus-frame"]')).toBeNull();
    await act(async () => { button('Guardar cambios')!.dispatchEvent(new MouseEvent('click', { bubbles: true })); });
    const payload = mutate.mock.calls[0][0];
    expect(payload.bannerPositionX).toBe(20);
    expect(payload.bannerPositionY).toBe(80);
  });
});
