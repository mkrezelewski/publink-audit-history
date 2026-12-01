import type { AuditAction, AuditCategory, DocumentStatusCode } from '../api/types';

export type DatePreset = 'all' | '30d' | '2026' | '2025' | '2024' | 'custom';

export const CATEGORY_OPTIONS: { key: AuditCategory; label: string }[] = [
  { key: 'all', label: 'Wszystkie' },
  { key: 'financial', label: 'Zmiany finansowe' },
  { key: 'deleted', label: 'Usunięcia' },
  { key: 'annex', label: 'Aneksy' },
  { key: 'dates', label: 'Zmiany dat' },
  { key: 'cru', label: 'CRU i jawność' },
];

export const PRESET_OPTIONS: { key: DatePreset; label: string }[] = [
  { key: 'all', label: 'Wszystkie' },
  { key: '30d', label: 'Ostatnie 30 dni' },
  { key: '2026', label: 'Rok 2026' },
  { key: '2025', label: 'Rok 2025' },
  { key: '2024', label: 'Rok 2024' },
  { key: 'custom', label: 'Własny zakres' },
];

const plDateTimeFormatter = new Intl.DateTimeFormat('pl-PL', {
  timeZone: 'Europe/Warsaw',
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
});

export function formatPolishDateTime(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return plDateTimeFormatter.format(d);
}

export function formatNumberPl(n: number): string {
  return new Intl.NumberFormat('pl-PL').format(n);
}

export function pluralizePl(n: number, one: string, few: string, many: string): string {
  const abs = Math.abs(n);
  if (abs === 1) return one;
  const mod10 = abs % 10;
  const mod100 = abs % 100;
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return few;
  return many;
}

export function getPresetRange(preset: DatePreset): { from?: string; to?: string; label: string } {
  const now = new Date();
  const toIsoDate = (d: Date) => {
    const y = d.getFullYear();
    const m = String(d.getMonth() + 1).padStart(2, '0');
    const day = String(d.getDate()).padStart(2, '0');
    return `${y}-${m}-${day}`;
  };

  switch (preset) {
    case '30d': {
      const start = new Date(now);
      start.setDate(start.getDate() - 30);
      return { from: toIsoDate(start), to: toIsoDate(now), label: 'Ostatnie 30 dni' };
    }
    case '2026':
      return { from: '2026-01-01', to: '2026-12-31', label: 'Rok budżetowy 2026' };
    case '2025':
      return { from: '2025-01-01', to: '2025-12-31', label: 'Rok budżetowy 2025' };
    case '2024':
      return { from: '2024-01-01', to: '2024-12-31', label: 'Rok budżetowy 2024' };
    case 'all':
      return { label: 'Cały dostępny okres' };
    case 'custom':
      return { label: 'Własny zakres dat' };
  }
}

export function getActionBadgeClass(action: AuditAction): string {
  switch (action) {
    case 'Added':
    case 'Restored':
    case 'Approved':
      return 'badge badge-green';
    case 'Deleted':
    case 'CruWithdrawn':
      return 'badge badge-red';
    case 'CruPublished':
      return 'badge badge-purple';
    case 'Modified':
    default:
      return 'badge badge-blue';
  }
}

export function getStatusBadgeClass(statusCode: DocumentStatusCode): string {
  switch (statusCode) {
    case 'Active':
      return 'badge badge-green';
    case 'Deleted':
      return 'badge badge-red';
    case 'Draft':
      return 'badge badge-blue';
    default:
      return 'badge badge-gray';
  }
}

export function getObjectTagClass(objectType: string, isViaAnnex: boolean): string {
  if (isViaAnnex || objectType === 'Annex' || objectType === 'AnnexChange') {
    return 'obj-tag obj-tag-amber';
  }
  if (objectType === 'CruPublication' || objectType === 'Disclosure') {
    return 'obj-tag obj-tag-purple';
  }
  return 'obj-tag obj-tag-gray';
}
