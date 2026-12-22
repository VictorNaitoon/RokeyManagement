// @ts-nocheck
/**
 * Settings > Mi Negocio — Gerente/Empleado no pueden editar la portada del
 * dashboard desde Configuración: el input queda deshabilitado y no aparece
 * "Guardar cambios". La portada guardada se ve en solo lectura.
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
    bannerURL: null as string | null,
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
      user: { id: 1, nombre: 'Ana', apellido: 'Pérez', email: 'ana@test.com', rol: 'Gerente' },
    }),
}));

// El Select de base-ui entra en un ciclo de updates muy lento en jsdom.
vi.mock('@/components/ui/select', () => ({
  Select: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
  SelectTrigger: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
  SelectValue: () => null,
  SelectContent: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
  SelectItem: ({ children }: { children?: React.ReactNode }) => <div>{children}</div>,
}));

import { SettingsPage } from '@/pages/settings/SettingsPage';
const BANNER_URL = 'https://res.cloudinary.com/demo/image/upload/v1/productos/portada.jpg';

describe('Settings > Mi Negocio — portada del dashboard (solo Dueño)', () => {
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    negocio.bannerURL = null;
    (window as unknown as { cloudinary: unknown }).cloudinary = {
      createUploadWidget: vi.fn(() => ({ open: vi.fn(), close: vi.fn() })),
    };
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root?.unmount());
    container.remove();
    document.body.innerHTML = '';
    delete (window as unknown as { cloudinary?: unknown }).cloudinary;
    vi.clearAllMocks();
  });

  async function renderAndOpenNegocio() {
    await act(async () => {
      root?.render(<SettingsPage />);
    });
    const tab = [...document.querySelectorAll('button')].find(
      (b) => (b.textContent ?? '').trim() === 'Mi Negocio'
    );
    expect(tab, 'tab Mi Negocio').toBeTruthy();
    await act(async () => {
      tab!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    });
    const label = [...container.querySelectorAll('label')].find((l) =>
      (l.textContent ?? '').includes('Portada del dashboard')
    );
    expect(label, 'label Portada del dashboard').toBeTruthy();
    return label!.closest('div') as HTMLDivElement;
  }

  it('Gerente no puede subir la portada (input deshabilitado) ni guardar el formulario', async () => {
    const section = await renderAndOpenNegocio();

    const fileInput = section.querySelector('input[type="file"]') as HTMLInputElement | null;
    expect(fileInput, 'input de archivo de portada').toBeTruthy();
    expect(fileInput!.disabled).toBe(true);

    const uploadButton = [...section.querySelectorAll('button')].find((b) =>
      (b.textContent ?? '').includes('Subir portada')
    ) as HTMLButtonElement | undefined;
    expect(uploadButton, 'botón subir portada').toBeTruthy();
    expect(uploadButton!.disabled).toBe(true);

    const save = [...document.querySelectorAll('button')].find(
      (b) => (b.textContent ?? '').trim() === 'Guardar cambios'
    );
    expect(save, 'Gerente no ve Guardar cambios').toBeUndefined();
  });

  it('Gerente ve la portada guardada sin botón para quitarla', async () => {
    negocio.bannerURL = BANNER_URL;
    const section = await renderAndOpenNegocio();

    const preview = section.querySelector('img[alt="Portada del negocio"]') as HTMLImageElement | null;
    expect(preview, 'preview de portada').toBeTruthy();
    expect(preview!.src).toBe(BANNER_URL);
    expect(section.querySelector('button.bg-destructive'), 'sin botón quitar').toBeNull();
  });
});
