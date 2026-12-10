/**
 * CompraDetalleDialog - View Compra details
 * RoKey MANAGEMENT - Multi-tenant SaaS ERP/POS for locksmiths
 *
 * Shows the supplier data, the purchase lines and the total.
 */

import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/components/ui/table';
import { formatFecha } from '@/lib/format';
import type { Compra } from '@/types';

interface CompraDetalleDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  compra: Compra | null;
}

function formatMoney(value: number): string {
  return `$${value.toLocaleString('es-AR', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  })}`;
}

export function CompraDetalleDialog({
  open,
  onOpenChange,
  compra,
}: CompraDetalleDialogProps) {
  if (!compra) return null;

  const detalles = compra.detalles ?? [];
  const totalUnidades = detalles.reduce((sum, detalle) => sum + detalle.cantidad, 0);

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-[720px] max-h-[90vh] overflow-y-auto">
        <DialogHeader>
          <DialogTitle className="flex flex-wrap items-center gap-2 pr-8">
            Detalle de Compra #{compra.id}
            <Badge variant={compra.anulada ? 'destructive' : 'default'}>
              {compra.anulada ? 'Anulada' : 'Activa'}
            </Badge>
          </DialogTitle>
          <DialogDescription>
            Información completa de la compra y sus productos.
          </DialogDescription>
        </DialogHeader>

        {/* Purchase metadata */}
        <div className="grid grid-cols-1 gap-3 rounded-lg border p-3 text-sm sm:grid-cols-3">
          <div>
            <p className="text-muted-foreground">Proveedor</p>
            <p className="font-medium">{compra.nombreProveedor || '-'}</p>
          </div>
          <div>
            <p className="text-muted-foreground">Nº Comprobante</p>
            <p className="font-medium">{compra.numeroComprobante || '-'}</p>
          </div>
          <div>
            <p className="text-muted-foreground">Fecha</p>
            <p className="font-medium">{formatFecha(compra.fechaCompra)}</p>
          </div>
        </div>

        {/* Cancellation reason */}
        {compra.anulada && compra.motivoAnulacion && (
          <div className="rounded-lg border border-destructive/30 bg-destructive/5 p-3 text-sm">
            <p className="font-medium text-destructive">Motivo de anulación</p>
            <p className="text-muted-foreground">{compra.motivoAnulacion}</p>
          </div>
        )}

        {/* Purchase lines */}
        <div className="rounded-lg border">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Producto</TableHead>
                <TableHead className="text-right">Cantidad</TableHead>
                <TableHead className="text-right">Costo unitario</TableHead>
                <TableHead className="text-right">Subtotal</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {detalles.length === 0 ? (
                <TableRow>
                  <TableCell
                    colSpan={4}
                    className="py-6 text-center text-muted-foreground"
                  >
                    No hay productos registrados en esta compra.
                  </TableCell>
                </TableRow>
              ) : (
                detalles.map((detalle) => (
                  <TableRow key={detalle.id}>
                    <TableCell className="font-medium">
                      {detalle.nombreProducto || `Producto #${detalle.idProducto}`}
                    </TableCell>
                    <TableCell className="text-right">{detalle.cantidad}</TableCell>
                    <TableCell className="text-right">
                      {formatMoney(detalle.precioUnitario)}
                    </TableCell>
                    <TableCell className="text-right">
                      {formatMoney(detalle.cantidad * detalle.precioUnitario)}
                    </TableCell>
                  </TableRow>
                ))
              )}
            </TableBody>
          </Table>
        </div>

        {/* Totals */}
        <div className="flex items-center justify-between rounded-lg bg-muted p-3">
          <div className="text-sm text-muted-foreground">
            {detalles.length} {detalles.length === 1 ? 'producto' : 'productos'}
            {detalles.length > 0 && ` · ${totalUnidades} unidades`}
          </div>
          <div className="text-right">
            <p className="text-sm text-muted-foreground">Total de la compra</p>
            <p className="text-lg font-bold">{formatMoney(compra.totalGasto)}</p>
          </div>
        </div>

        <DialogFooter>
          <Button variant="outline" onClick={() => onOpenChange(false)}>
            Cerrar
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
