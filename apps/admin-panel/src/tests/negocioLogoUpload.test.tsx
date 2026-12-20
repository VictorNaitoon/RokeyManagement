// @ts-nocheck
/**
 * Settings > Mi Negocio — el logo se sube como imagen y se guarda su URL.
 * Regresión: antes era un input de texto para pegar una URL.
 */

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';

// Referencias estables: NegocioTab tiene useEffect([negocio]) + setForm;
// devolver un objeto nuevo por render dispara un loop infinito.
const { mutate, negocio } = vi.hoisted(() => ({
  mutate: vi.fn(),
  negocio: {
    id: 1,
    nombre: 'Cerrajería Test',
    cuit: '20-12345678-9',
    direccion: 'Calle 123',
    logoURL: null,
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

const SECURE_URL = 'https://res.cloudinary.com/demo/image/upload/v1/productos/logo.png';

describe('Settings > Mi Negocio — logo como imagen', () => {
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

  it('sube una imagen de logo y guarda la URL al guardar el negocio', async () => {
    await act(async () => {
      root?.render(<SettingsPage />);
    });

    clickByText('Mi Negocio');

    // La pestaña ya no pide pegar una URL de texto
    expect(container.textContent).not.toContain('Logo URL');

    // Hay un control de subida de imagen para el logo
    const fileInput = container.querySelector('input[type="file"]') as HTMLInputElement | null;
    expect(fileInput, 'input de archivo para el logo').toBeTruthy();

    const file = new File(['fake-image'], 'logo.png', { type: 'image/png' });
    Object.defineProperty(fileInput!, 'files', { value: [file], configurable: true });
    await act(async () => {
      fileInput!.dispatchEvent(new Event('change', { bubbles: true }));
    });

    // La imagen subida se previsualiza como logo del negocio
    const preview = container.querySelector('img[alt="Logo del negocio"]') as HTMLImageElement | null;
    expect(preview?.src).toBe(SECURE_URL);

    // Al guardar, la URL subida viaja en el payload del negocio
    clickByText('Guardar cambios');
    expect(mutate).toHaveBeenCalledTimes(1);
    expect(mutate).toHaveBeenCalledWith(
      expect.objectContaining({
        nombre: 'Cerrajería Test',
        cuit: '20-12345678-9',
        direccion: 'Calle 123',
        logoURL: SECURE_URL,
      })
    );
  });
});
