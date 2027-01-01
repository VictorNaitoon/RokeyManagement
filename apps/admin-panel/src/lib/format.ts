/**
 * Format Helpers - Shared currency/number formatting for the admin panel
 * RoKey MANAGEMENT - Multi-tenant SaaS ERP/POS for locksmiths
 */

const currencyFormatter = new Intl.NumberFormat('es-AR', {
  style: 'currency',
  currency: 'ARS',
  minimumFractionDigits: 0,
  maximumFractionDigits: 0,
});

const numberFormatter = new Intl.NumberFormat('es-AR');

const argentinaDateFormatter = new Intl.DateTimeFormat('es-AR', {
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  timeZone: 'America/Argentina/Buenos_Aires',
});

const argentinaIsoDateFormatter = new Intl.DateTimeFormat('en-CA', {
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  timeZone: 'America/Argentina/Buenos_Aires',
});

/** Matches an explicit UTC/offset designator at the end of an ISO timestamp. */
const EXPLICIT_ZONE_RE = /(?:Z|[+-]\d{2}:?\d{2})$/i;

/** Formats the YYYY-MM-DD date part as dd/MM/yyyy without any timezone conversion. */
function formatDatePart(iso: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso);
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const date = new Date(Date.UTC(year, month - 1, day));
  if (
    date.getUTCFullYear() !== year ||
    date.getUTCMonth() !== month - 1 ||
    date.getUTCDate() !== day
  ) {
    return null;
  }
  return `${match[3]}/${match[2]}/${match[1]}`;
}

/**
 * Format an ARS amount without decimals (matches the dashboard voice)
 */
export function formatCurrency(value: number): string {
  return currencyFormatter.format(value);
}

/**
 * Format an integer with es-AR thousands separators
 */
export function formatNumber(value: number): string {
  return numberFormatter.format(value);
}

/**
 * Format a sale timestamp as HH:mm
 */
export function formatHora(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '--:--';
  return new Intl.DateTimeFormat('es-AR', {
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
  }).format(date);
}

/**
 * Format an ISO timestamp as dd/MM/yyyy using the Argentina calendar day.
 * Timestamps with an explicit zone are real instants and must be converted:
 * at 21:00 Argentina UTC is already the next day. Values without a zone
 * (or date-only yyyy-MM-dd) keep their literal calendar date.
 */
export function formatFecha(iso: string | null | undefined): string {
  if (!iso) return '—';
  const value = iso.trim();
  if (!EXPLICIT_ZONE_RE.test(value)) {
    return formatDatePart(value) ?? '—';
  }
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return argentinaDateFormatter.format(date);
}

/**
 * Format a calendar date stored as UTC midnight (for example a quote due date).
 * The stored date part is the intended day and must not be shifted to UTC-3.
 */
export function formatCalendarDate(iso: string | null | undefined): string {
  if (!iso) return '—';
  return formatDatePart(iso.trim()) ?? '—';
}

/**
 * Return the Argentina calendar date (YYYY-MM-DD) for the given instant.
 * A quote created after 21:00 Argentina must use the same Argentina day, not
 * the next UTC day.
 */
export function argentinaDateString(date: Date = new Date()): string {
  const parts = argentinaIsoDateFormatter.formatToParts(date);
  const get = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((part) => part.type === type)?.value ?? '';
  return `${get('year')}-${get('month')}-${get('day')}`;
}
