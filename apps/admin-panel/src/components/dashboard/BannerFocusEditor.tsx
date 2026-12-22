/**
 * BannerFocusEditor - Drag the cover image inside its 3:1 frame to choose the
 * visible area (Facebook-style focus point). Values are percentages 0-100.
 * RoKey MANAGEMENT - Multi-tenant SaaS ERP/POS for locksmiths
 */

import { useRef, useState, type KeyboardEvent, type PointerEvent as ReactPointerEvent } from 'react';
import { cn } from '@/lib/utils';

export interface BannerFocusEditorProps {
  /** Imagen de portada a encuadrar. */
  src: string;
  /** Punto de enfoque horizontal 0-100. */
  x: number;
  /** Punto de enfoque vertical 0-100. */
  y: number;
  onChange: (x: number, y: number) => void;
  className?: string;
}

const clampPercent = (value: number) => Math.min(100, Math.max(0, Math.round(value)));

interface DragState {
  pointerId: number;
  startClientX: number;
  startClientY: number;
  startX: number;
  startY: number;
}

export function BannerFocusEditor({ src, x, y, onChange, className }: BannerFocusEditorProps) {
  const frameRef = useRef<HTMLDivElement>(null);
  const imgRef = useRef<HTMLImageElement>(null);
  const dragRef = useRef<DragState | null>(null);
  const [isDragging, setIsDragging] = useState(false);

  const endDrag = (event?: ReactPointerEvent<HTMLDivElement>) => {
    const drag = dragRef.current;
    dragRef.current = null;
    setIsDragging(false);
    if (event && drag) {
      try {
        event.currentTarget.releasePointerCapture?.(drag.pointerId);
      } catch {
        // jsdom / navegadores sin pointer capture
      }
    }
  };

  const handlePointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (!imgRef.current) return;
    dragRef.current = {
      pointerId: event.pointerId,
      startClientX: event.clientX,
      startClientY: event.clientY,
      startX: x,
      startY: y,
    };
    setIsDragging(true);
    try {
      event.currentTarget.setPointerCapture?.(event.pointerId);
    } catch {
      // jsdom / navegadores sin pointer capture
    }
  };

  const handlePointerMove = (event: ReactPointerEvent<HTMLDivElement>) => {
    const drag = dragRef.current;
    const frame = frameRef.current;
    const img = imgRef.current;
    if (!drag || !frame || !img) return;

    const rect = frame.getBoundingClientRect();
    if (rect.width === 0 || rect.height === 0) return;

    // Si la imagen todavía no cargó (naturalWidth 0) asumimos cuadrada:
    // es el caso más común y da una sensibilidad razonable al arrastre.
    const naturalWidth = img.naturalWidth || rect.height;
    const naturalHeight = img.naturalHeight || rect.height;
    const scale = Math.max(rect.width / naturalWidth, rect.height / naturalHeight);
    const renderedWidth = naturalWidth * scale;
    const renderedHeight = naturalHeight * scale;
    const overflowX = renderedWidth - rect.width;
    const overflowY = renderedHeight - rect.height;

    const deltaX = event.clientX - drag.startClientX;
    const deltaY = event.clientY - drag.startClientY;
    // Arrastrar la imagen hacia la derecha revela su lado izquierdo: baja el %.
    const nextX = overflowX > 0 ? drag.startX - (deltaX / overflowX) * 100 : drag.startX;
    const nextY = overflowY > 0 ? drag.startY - (deltaY / overflowY) * 100 : drag.startY;

    onChange(clampPercent(nextX), clampPercent(nextY));
  };

  const handleKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const step = event.shiftKey ? 1 : 5;
    if (event.key === 'ArrowLeft') onChange(clampPercent(x - step), y);
    else if (event.key === 'ArrowRight') onChange(clampPercent(x + step), y);
    else if (event.key === 'ArrowUp') onChange(x, clampPercent(y - step));
    else if (event.key === 'ArrowDown') onChange(x, clampPercent(y + step));
    else return;
    event.preventDefault();
  };

  return (
    <div
      ref={frameRef}
      data-testid="banner-focus-frame"
      role="application"
      aria-label="Ajustar encuadre de la portada"
      tabIndex={0}
      onPointerDown={handlePointerDown}
      onPointerMove={handlePointerMove}
      onPointerUp={endDrag}
      onPointerCancel={endDrag}
      onKeyDown={handleKeyDown}
      className={cn(
        'relative aspect-[3/1] w-full touch-none select-none overflow-hidden rounded-lg border bg-muted outline-none focus-visible:ring-2 focus-visible:ring-ring',
        isDragging ? 'cursor-grabbing' : 'cursor-grab',
        className
      )}
    >
      <img
        ref={imgRef}
        src={src}
        alt="Vista previa del encuadre"
        draggable={false}
        className="pointer-events-none h-full w-full object-cover"
        style={{ objectPosition: `${x}% ${y}%` }}
      />
    </div>
  );
}
