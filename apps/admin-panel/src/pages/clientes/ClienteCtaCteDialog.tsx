/**
 * ClienteCtaCteDialog - Dialog for viewing customer account current
 * RoKey MANAGEMENT - Multi-tenant SaaS ERP/POS for locksmiths
 * 
 * Phase 6: Cliente Cuenta Corriente
 */

import * as React from 'react';
import { CreditCard, DollarSign, Wallet } from 'lucide-react';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select';
import { useClienteSaldo, useClienteVentas, useRegistrarPagoVenta } from '@/hooks';
import type { Cliente, MetodoPagoVenta, VentaResumenCliente } from '@/types';

export interface ClienteCtaCteDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  cliente: Cliente | null;
}

const METODOS_PAGO: { value: MetodoPagoVenta; label: string }[] = [
  { value: 'Efectivo', label: 'Efectivo' },
  { value: 'TarjetaCredito', label: 'Tarjeta de Crédito' },
  { value: 'TarjetaDebito', label: 'Tarjeta de Débito' },
  { value: 'Transferencia', label: 'Transferencia' },
  { value: 'MercadoPago', label: 'Mercado Pago' },
];

const METODOS_PAGO_ITEMS: Record<string, string> = Object.fromEntries(
  METODOS_PAGO.map((metodo) => [metodo.value, metodo.label])
);

const formatMoney = (value: number) => `$${value.toFixed(2)}`;

function extractErrorMessage(error: unknown): string {
  const err = error as { response?: { data?: { message?: string; detail?: string; error?: string } } };
  return (
    err.response?.data?.message ||
    err.response?.data?.detail ||
    err.response?.data?.error ||
    'No se pudo registrar el pago'
  );
}

export function ClienteCtaCteDialog({
  open,
  onOpenChange,
  cliente,
}: ClienteCtaCteDialogProps) {
  // Queries
  const { data: saldo, isLoading: loadingSaldo } = useClienteSaldo(cliente?.id ?? null);
  const { data: ventasData, isLoading: loadingVentas } = useClienteVentas(cliente?.id ?? null);

  // Registrar pago
  const registrarPago = useRegistrarPagoVenta();
  const [pagandoVentaId, setPagandoVentaId] = React.useState<number | null>(null);
  const [metodoPago, setMetodoPago] = React.useState<MetodoPagoVenta>('Efectivo');
  const [monto, setMonto] = React.useState('');
  const [errorPago, setErrorPago] = React.useState<string | null>(null);

  React.useEffect(() => {
    if (!open) {
      setPagandoVentaId(null);
      setErrorPago(null);
    }
  }, [open]);

  const isLoading = loadingSaldo || loadingVentas;

  const abrirPago = (venta: VentaResumenCliente) => {
    setPagandoVentaId(venta.id);
    setMetodoPago('Efectivo');
    setMonto(venta.saldoPendiente > 0 ? venta.saldoPendiente.toFixed(2) : '');
    setErrorPago(null);
  };

  const cerrarPago = () => {
    setPagandoVentaId(null);
    setErrorPago(null);
  };

  const handleRegistrarPago = async (venta: VentaResumenCliente) => {
    const montoNum = Number(monto);
    if (!monto || !Number.isFinite(montoNum) || montoNum <= 0) {
      setErrorPago('Ingresá un monto mayor a cero.');
      return;
    }
    if (montoNum > venta.saldoPendiente + 0.005) {
      setErrorPago(`El monto no puede superar el saldo pendiente (${formatMoney(venta.saldoPendiente)}).`);
      return;
    }

    setErrorPago(null);
    try {
      await registrarPago.mutateAsync({
        idVenta: venta.id,
        metodoPago,
        monto: montoNum,
      });
      setPagandoVentaId(null);
      setMonto('');
    } catch (error) {
      setErrorPago(extractErrorMessage(error));
    }
  };

  const ventasPendientes = saldo?.ventasPendientes ?? [];
  const limiteLabel = !saldo
    ? 'Sin límite'
    : !saldo.permiteFiado
      ? 'No habilitado'
      : saldo.limiteCredito == null
        ? 'Sin límite'
        : formatMoney(saldo.limiteCredito);

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-w-4xl max-h-[90vh] overflow-y-auto">
        <DialogHeader>
          <DialogTitle>Cuenta Corriente - {cliente?.nombre} {cliente?.apellido}</DialogTitle>
          <DialogDescription>
            Resumen de cuenta y movimientos del cliente
          </DialogDescription>
        </DialogHeader>

        {isLoading ? (
          <div className="flex items-center justify-center py-8">
            <div className="animate-spin rounded-full h-8 w-8 border-b-2 border-primary"></div>
          </div>
        ) : (
          <div className="space-y-6">
            {/* Saldo Summary */}
            <div className="grid grid-cols-1 gap-4">
              <Card>
                <CardHeader className="pb-2">
                  <CardTitle className="text-sm font-medium text-muted-foreground">
                    Saldo Pendiente
                  </CardTitle>
                </CardHeader>
                <CardContent>
                  <div className="flex items-center gap-2">
                    <DollarSign className="h-5 w-5 text-muted-foreground" />
                    <span className="text-2xl font-bold truncate" data-testid="cta-cte-saldo-pendiente">
                      {formatMoney(saldo?.saldoPendiente ?? 0)}
                    </span>
                  </div>
                </CardContent>
              </Card>

              <Card>
                <CardHeader className="pb-2">
                  <CardTitle className="text-sm font-medium text-muted-foreground">
                    Total Fiado
                  </CardTitle>
                </CardHeader>
                <CardContent>
                  <div className="flex items-center gap-2">
                    <CreditCard className="h-5 w-5 text-muted-foreground" />
                    <span className="text-2xl font-bold truncate">
                      {formatMoney(saldo?.totalVentasFiado ?? 0)}
                    </span>
                  </div>
                </CardContent>
              </Card>

              <Card>
                <CardHeader className="pb-2">
                  <CardTitle className="text-sm font-medium text-muted-foreground">
                    Total Pagado
                  </CardTitle>
                </CardHeader>
                <CardContent>
                  <div className="flex items-center gap-2">
                    <Wallet className="h-5 w-5 text-muted-foreground" />
                    <span className="text-2xl font-bold truncate">
                      {formatMoney(saldo?.totalPagado ?? 0)}
                    </span>
                  </div>
                </CardContent>
              </Card>

              <Card>
                <CardHeader className="pb-2">
                  <CardTitle className="text-sm font-medium text-muted-foreground">
                    Límite de Crédito
                  </CardTitle>
                </CardHeader>
                <CardContent>
                  <div className="flex items-center gap-2">
                    <span className="text-2xl font-bold truncate" data-testid="cta-cte-limite">
                      {limiteLabel}
                    </span>
                  </div>
                </CardContent>
              </Card>
            </div>

            {/* Ventas pendientes con cobro */}
            <div>
              <h3 className="text-lg font-semibold mb-4">Ventas pendientes</h3>
              {ventasPendientes.length > 0 ? (
                <div className="space-y-2">
                  {ventasPendientes.map((venta) => (
                    <div
                      key={venta.id}
                      className="p-3 bg-muted/50 rounded-lg space-y-3"
                      data-testid={`cta-cte-venta-${venta.id}`}
                    >
                      <div className="flex items-center justify-between gap-3">
                        <div>
                          <div className="font-medium">Venta #{venta.id}</div>
                          <div className="text-sm text-muted-foreground">
                            {new Date(venta.fechaVenta).toLocaleDateString('es-AR')} · Total {formatMoney(venta.totalVenta)} · Pagado {formatMoney(venta.totalPagado)}
                          </div>
                          <div className="text-sm font-semibold text-destructive">
                            Saldo: {formatMoney(venta.saldoPendiente)}
                          </div>
                        </div>
                        <Button
                          type="button"
                          size="sm"
                          variant="outline"
                          onClick={() => abrirPago(venta)}
                          disabled={registrarPago.isPending}
                        >
                          Registrar pago
                        </Button>
                      </div>

                      {pagandoVentaId === venta.id && (
                        <div className="space-y-2 border-t pt-3">
                          <div className="flex flex-col sm:flex-row gap-2 sm:items-center">
                            <Select
                              items={METODOS_PAGO_ITEMS}
                              value={metodoPago}
                              onValueChange={(value) => setMetodoPago(value as MetodoPagoVenta)}
                            >
                              <SelectTrigger className="w-[170px]" aria-label="Método de pago">
                                <SelectValue />
                              </SelectTrigger>
                              <SelectContent>
                                {METODOS_PAGO.map((metodo) => (
                                  <SelectItem key={metodo.value} value={metodo.value}>
                                    {metodo.label}
                                  </SelectItem>
                                ))}
                              </SelectContent>
                            </Select>
                            <Input
                              type="number"
                              step="0.01"
                              min="0"
                              max={venta.saldoPendiente}
                              className="flex-1 tabular-nums"
                              placeholder="Monto"
                              aria-label="Monto del pago"
                              value={monto}
                              onChange={(e) => {
                                setMonto(e.target.value);
                                setErrorPago(null);
                              }}
                            />
                            <Button
                              type="button"
                              size="sm"
                              onClick={() => handleRegistrarPago(venta)}
                              disabled={registrarPago.isPending}
                            >
                              {registrarPago.isPending ? 'Registrando...' : 'Confirmar pago'}
                            </Button>
                            <Button
                              type="button"
                              size="sm"
                              variant="ghost"
                              onClick={cerrarPago}
                              disabled={registrarPago.isPending}
                            >
                              Cancelar
                            </Button>
                          </div>
                          {errorPago && (
                            <p className="text-xs text-destructive" data-testid="cta-cte-pago-error">
                              {errorPago}
                            </p>
                          )}
                        </div>
                      )}
                    </div>
                  ))}
                </div>
              ) : (
                <div className="text-center py-6 text-muted-foreground border border-dashed rounded-lg">
                  No hay ventas pendientes
                </div>
              )}
            </div>

            {/* Ventas List */}
            <div>
              <h3 className="text-lg font-semibold mb-4">Últimas Ventas</h3>
              {ventasData?.ventas && ventasData.ventas.length > 0 ? (
                <div className="space-y-2">
                  {ventasData.ventas.map((venta) => (
                    <div
                      key={venta.id}
                      className="flex items-center justify-between p-3 bg-muted/50 rounded-lg"
                    >
                      <div className="flex items-center gap-3">
                        <div>
                          <div className="font-medium">Venta #{venta.id}</div>
                          <div className="text-sm text-muted-foreground">
                            {new Date(venta.fecha).toLocaleDateString('es-AR')}
                          </div>
                        </div>
                      </div>
                      <div className="text-right">
                        <div className="font-medium">{formatMoney(venta.total)}</div>
                        {venta.saldoPendiente > 0 && (
                          <div className="text-xs text-muted-foreground">
                            Saldo: {formatMoney(venta.saldoPendiente)}
                          </div>
                        )}
                        <Badge variant={venta.estado === 'Activa' ? 'default' : 'secondary'}>
                          {venta.estado}
                        </Badge>
                      </div>
                    </div>
                  ))}
                </div>
              ) : (
                <div className="text-center py-8 text-muted-foreground">
                  No hay ventas registradas para este cliente
                </div>
              )}
            </div>
          </div>
        )}
      </DialogContent>
    </Dialog>
  );
}

export default ClienteCtaCteDialog;
