// @ts-nocheck
/**
 * Settings > Mi Negocio — la portada del dashboard se sube como imagen
 * (variante ancha) y se guarda en Negocio.BannerURL al guardar el negocio.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';

const { mutate, negocio } = vi.hoisted(() => ({
  mutate: vi.fn(),
  negocio: {
    id: 1,
    nombre: 'Cerrajería Test',
    cuit: '20-12345678-9',
    direccion: 'Calle 123',
    logoURL: null,
    bannerURL: null,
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
}));

vi.mock('@/hooks/useNegocio', () => ({
  useNegocio: () => ({ data: negocio, isLoading: false, error: null }),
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

vi.mock('@/stores/authStore', () => ({
  authStore: (selector: (state: unknown) => unknown) =>
    selector({
      user: { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Dueño' },
    }),
}));

// El Select de base-ui entra en un ciclo de updates muy lento en jsdom
// (~40s por re-render de NegocioTab). No es parte de lo que probamos acá.
vi.mock('@/components/ui/select', () => ({
  Select: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
  SelectTrigger: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
  SelectValue: () => null,
  SelectContent: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
  SelectItem: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
}));

import { SettingsPage } from '@/pages/settings/SettingsPage';

const SECURE_URL = 'https://res.cloudinary.com/demo/image/upload/v1/productos/portada.jpg';

describe('Settings > Mi Negocio — portada del dashboard', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    (window as unknown as { cloudinary: unknown }).cloudinary = {
      createUploadWidget: vi.fn(() => ({ open: vi.fn(), close: vi.fn() })),
    };
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({ ok: true, json: async () => ({ secure_url: SECURE_URL }) }))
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

  function clickByText(text: string) {
    const button = [...document.querySelectorAll('button')].find(
      (b) => (b.textContent ?? '').trim() === text
    );
    expect(button, `botón "${text}"`).toBeTruthy();
    act(() => {
      button!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
    return button!;
  }

  it('sube una imagen de portada y guarda bannerURL al guardar el negocio', async () => {
    await act(async () => {
      root?.render(<SettingsPage />);
    });

    clickByText('Mi Negocio');

    const label = [...container.querySelectorAll('label')].find((l) =>
      (l.textContent ?? '').includes('Portada del dashboard')
    );
    expect(label, 'label "Portada del dashboard"').toBeTruthy();

    const fileInput = label!.closest('div')?.querySelector('input[type="file"]') as HTMLInputElement | null;
    expect(fileInput, 'input de archivo para la portada').toBeTruthy();

    const file = new File(['fake-image'], 'portada.jpg', { type: 'image/jpeg' });
    Object.defineProperty(fileInput!, 'files', { value: [file], configurable: true });
    await act(async () => {
      fileInput!.dispatchEvent(new Event('change', { bubbles: true }));
    });

    // La imagen subida se previsualiza como portada del negocio
    const preview = container.querySelector('img[alt="Portada del negocio"]') as HTMLImageElement | null;
    expect(preview?.src).toBe(SECURE_URL);

    // Al guardar, la URL de la portada viaja en el payload del negocio
    clickByText('Guardar cambios');
    expect(mutate).toHaveBeenCalledTimes(1);
    expect(mutate).toHaveBeenCalledWith(
      expect.objectContaining({
        nombre: 'Cerrajería Test',
        cuit: '20-12345678-9',
        direccion: 'Calle 123',
        bannerURL: SECURE_URL,
      })
    );
  });
});
