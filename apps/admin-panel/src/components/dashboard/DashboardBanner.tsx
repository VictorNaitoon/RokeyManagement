/**
 * DashboardBanner - Cover banner for the Inicio page (Facebook-style cover)
 * RoKey MANAGEMENT - Multi-tenant SaaS ERP/POS for locksmiths
 *
 * Replaces the welcome header block: shows the business cover image (Negocio.BannerURL)
 * or a brand gradient fallback, with the greeting and refresh controls overlaid.
 * Only the Dueño can change or remove the cover from here.
 */

import { useState } from 'react';
import { Camera, Clock, RefreshCw } from 'lucide-react';
import { Button } from '@/components/ui/button';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog';
import { ImageUpload } from '@/components/ui/ImageUpload';
import { BannerFocusEditor } from '@/components/dashboard/BannerFocusEditor';
import { useNegocio, useUpdateNegocio } from '@/hooks/useNegocio';
import { buildActualizarNegocioPayload } from '@/lib/negocio';

export interface DashboardBannerProps {
  userName?: string;
  canEdit: boolean;
  /** Si es false no se pide el negocio (SuperAdmin recibe 403 en /api/v1/negocio). */
  enabled?: boolean;
  lastUpdated: Date | null;
  secondsAgo: number;
  isFetching: boolean;
  onRefresh: () => void;
}

function formatSecondsAgo(seconds: number): string {
  if (seconds < 60) {
    return seconds === 1 ? '1 segundo' : `${seconds} segundos`;
  }
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) {
    return minutes === 1 ? '1 minuto' : `${minutes} minutos`;
  }
  const hours = Math.floor(minutes / 60);
  return hours === 1 ? '1 hora' : `${hours} horas`;
}

export function DashboardBanner({
  userName,
  canEdit,
  enabled = true,
  lastUpdated,
  secondsAgo,
  isFetching,
  onRefresh,
}: DashboardBannerProps) {
  const { data: negocio } = useNegocio({ enabled });
  const { mutate: updateNegocio, isPending } = useUpdateNegocio('Portada actualizada');
  const [dialogOpen, setDialogOpen] = useState(false);
  const [draftBanner, setDraftBanner] = useState<string | null>(null);
  const [draftPosition, setDraftPosition] = useState({ x: 50, y: 50 });

  const bannerURL = negocio?.bannerURL ?? null;
  const bannerPositionX = negocio?.bannerPositionX ?? 50;
  const bannerPositionY = negocio?.bannerPositionY ?? 50;

  const openDialog = () => {
    setDraftBanner(bannerURL);
    setDraftPosition({ x: bannerPositionX, y: bannerPositionY });
    setDialogOpen(true);
  };

  const handleSave = () => {
    if (!negocio) return;
    updateNegocio(
      buildActualizarNegocioPayload(negocio, {
        bannerURL: draftBanner || null,
        bannerPositionX: draftPosition.x,
        bannerPositionY: draftPosition.y,
      }),
      { onSuccess: () => setDialogOpen(false) }
    );
  };

  return (
    <section
      aria-label="Portada del negocio"
      className="relative overflow-hidden rounded-xl border bg-muted"
    >
      <div className="relative h-44 w-full sm:h-56 lg:h-64">
        {bannerURL ? (
          <img
            src={bannerURL}
            alt="Portada del negocio"
            className="h-full w-full object-cover"
            style={{ objectPosition: `${bannerPositionX}% ${bannerPositionY}%` }}
          />
        ) : (
          <div
            data-testid="dashboard-banner-fallback"
            className="h-full w-full bg-linear-to-r from-[#6A4B9F] via-[#5A3F8A] to-[#0F766E]"
          />
        )}

        {/* Oscurece la parte inferior para que el saludo se lea sobre cualquier foto */}
        <div
          aria-hidden="true"
          className="absolute inset-0 bg-linear-to-t from-black/70 via-black/20 to-transparent"
        />

        {canEdit && (
          <Button
            type="button"
            variant="secondary"
            size="sm"
            onClick={openDialog}
            className="absolute top-3 right-3 bg-white/90 text-foreground shadow-sm hover:bg-white"
          >
            <Camera className="mr-1.5 h-4 w-4" />
            Cambiar portada
          </Button>
        )}

        <div className="absolute inset-x-0 bottom-0 flex flex-col gap-2 p-4 sm:flex-row sm:items-end sm:justify-between sm:p-6">
          <div className="min-w-0">
            <h1 className="text-2xl font-bold text-white">Inicio</h1>
            <p className="text-sm text-white/90 sm:text-base">
              {userName ? `Bienvenido, ${userName}` : 'Bienvenido al sistema de gestión'}
              {userName ? ' — sistema de gestión' : ''}
            </p>
          </div>

          <div className="flex shrink-0 items-center gap-3 text-xs text-white/90 sm:text-sm">
            {lastUpdated && (
              <span className="flex items-center gap-1.5">
                <Clock className="h-4 w-4" />
                Actualizado hace {formatSecondsAgo(secondsAgo)}
              </span>
            )}
            <Button
              variant="outline"
              size="sm"
              onClick={onRefresh}
              className="border-white/40 bg-white/10 text-white hover:bg-white/20 hover:text-white"
            >
              <RefreshCw className={`h-4 w-4 mr-1.5 ${isFetching ? 'animate-spin' : ''}`} />
              Actualizar
            </Button>
          </div>
        </div>
      </div>

      {canEdit && (
        <Dialog open={dialogOpen} onOpenChange={setDialogOpen}>
          <DialogContent className="sm:max-w-lg">
            <DialogHeader>
              <DialogTitle>Portada del dashboard</DialogTitle>
              <DialogDescription>
                Subí una foto de tu local o el logo de tu negocio. Se muestra como portada en Inicio.
              </DialogDescription>
            </DialogHeader>

            <ImageUpload
              variant="banner"
              value={draftBanner}
              onChange={(url) => setDraftBanner(url || null)}
              placeholder="Subir portada"
              alt="Vista previa de la portada"
              objectPosition={`${draftPosition.x}% ${draftPosition.y}%`}
            />

            {draftBanner && (
              <div className="space-y-2">
                <div className="flex items-center justify-between">
                  <p className="text-sm font-medium">Ajustá el encuadre</p>
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    onClick={() => setDraftPosition({ x: 50, y: 50 })}
                  >
                    Centrar
                  </Button>
                </div>
                <BannerFocusEditor
                  src={draftBanner}
                  x={draftPosition.x}
                  y={draftPosition.y}
                  onChange={(x, y) => setDraftPosition({ x, y })}
                />
                <p className="text-xs text-muted-foreground">
                  Arrastrá la imagen para elegir qué parte se ve en la portada.
                </p>
              </div>
            )}

            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setDialogOpen(false)}>
                Cancelar
              </Button>
              <Button
                type="button"
                onClick={handleSave}
                disabled={isPending || !negocio}
                className="bg-[#6A4B9F] hover:bg-[#5A3F8A]"
              >
                {isPending ? 'Guardando...' : 'Guardar portada'}
              </Button>
            </DialogFooter>
          </DialogContent>
        </Dialog>
      )}
    </section>
  );
}
