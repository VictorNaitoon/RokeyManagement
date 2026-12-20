// @ts-nocheck
/**
 * DashboardLayout — header: el logo del negocio reemplaza las iniciales.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';

const { LOGO_URL, negocio, negocioState, hookCalls, userState } = vi.hoisted(() => {
  const LOGO_URL = 'https://res.cloudinary.com/demo/image/upload/v1/productos/logo.png';
  return {
    LOGO_URL,
    negocio: {
      id: 1,
      nombre: 'Cerrajería Test',
      cuit: '20-12345678-9',
      direccion: 'Calle 123',
      estado: 'Activo',
      tipo: 'Cerrajeria',
      ingresosBrutos: 0,
      fechaInicioActividades: '2024-01-01',
      puntoDeVenta: null,
      telefono: null,
      email: null,
      condicionVentas: null,
      totalUsuarios: 1,
      totalProductos: 0,
    },
    negocioState: { logoURL: LOGO_URL as string | null },
    hookCalls: [] as Array<{ enabled?: boolean } | undefined>,
    userState: {
      user: { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' },
    },
  };
});

vi.mock('@/hooks/useNegocio', () => ({
  useNegocio: (options?: { enabled?: boolean }) => {
    hookCalls.push(options);
    const enabled = options?.enabled !== false;
    return {
      data: enabled ? { ...negocio, logoURL: negocioState.logoURL } : undefined,
      isLoading: false,
      error: null,
    };
  },
}));

vi.mock('@/stores/authStore', () => ({
  authStore: () => ({
    user: userState.user,
    logout: vi.fn(),
    isLoggingOut: false,
  }),
}));

vi.mock('react-router-dom', () => ({
  Outlet: () => null,
  Link: ({ children }: { children?: unknown }) => <a>{children}</a>,
  useLocation: () => ({ pathname: '/dashboard' }),
}));

vi.mock('sonner', () => ({
  toast: { warning: vi.fn(), error: vi.fn(), success: vi.fn() },
}));

import { DashboardLayout } from '@/components/layout/DashboardLayout';

describe('DashboardLayout — header con logo del negocio', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    negocioState.logoURL = LOGO_URL;
    userState.user = { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' };
    hookCalls.length = 0;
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

  async function renderLayout() {
    await act(async () => {
      root?.render(<DashboardLayout />);
    });
  }

  it('muestra el logo del negocio en lugar de las iniciales', async () => {
    await renderLayout();

    const logo = container.querySelector('img[alt="Logo del negocio"]') as HTMLImageElement | null;
    expect(logo, 'logo del negocio en el header').toBeTruthy();
    expect(logo!.src).toBe(LOGO_URL);

    // Las iniciales del usuario ya no se muestran; el nombre sí.
    expect(container.textContent).not.toContain('AP');
    expect(container.textContent).toContain('Ana');
  });

  it('usa las iniciales cuando el negocio no tiene logo', async () => {
    negocioState.logoURL = null;
    await renderLayout();

    expect(container.querySelector('img[alt="Logo del negocio"]')).toBeNull();
    expect(container.textContent).toContain('AP');
    expect(container.textContent).toContain('Ana');
  });

  it('no pide el negocio para SuperAdmin (la API responde 403)', async () => {
    userState.user = {
      id: 9,
      nombre: 'Super',
      apellido: 'Admin',
      email: 'admin@rokey.com',
      rol: 'SuperAdmin',
    };
    await renderLayout();

    expect(hookCalls.length).toBeGreaterThan(0);
    expect(hookCalls.every((options) => options?.enabled === false)).toBe(true);
    expect(container.querySelector('img[alt="Logo del negocio"]')).toBeNull();
    expect(container.textContent).toContain('SA');
  });
});
