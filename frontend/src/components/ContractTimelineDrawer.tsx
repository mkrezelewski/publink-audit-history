import { useEffect, useMemo, useRef, useState } from 'react';
import type { AuditCategory, DocumentTimelineResponse } from '../api/types';
import {
  CATEGORY_OPTIONS,
  formatPolishDateTime,
  getActionBadgeClass,
  getObjectTagClass,
  getStatusBadgeClass,
  pluralizePl,
} from '../utils/formatters';

interface ContractTimelineDrawerProps {
  open: boolean;
  organizationName: string;
  timeline: DocumentTimelineResponse | null;
  loading: boolean;
  error: string | null;
  exportError: string | null;
  exportNotice: string | null;
  category: AuditCategory;
  onCategoryChange: (cat: AuditCategory) => void;
  onClose: () => void;
  onExportCsv: () => void;
  exporting: boolean;
}

export function ContractTimelineDrawer({
  open,
  organizationName,
  timeline,
  loading,
  error,
  exportError,
  exportNotice,
  category,
  onCategoryChange,
  onClose,
  onExportCsv,
  exporting,
}: ContractTimelineDrawerProps) {
  const drawerRef = useRef<HTMLDivElement>(null);
  const closeBtnRef = useRef<HTMLButtonElement>(null);
  const [sortOrder, setSortOrder] = useState<'desc' | 'asc'>('desc');

  const sortedEvents = useMemo(() => {
    if (!timeline?.events) return [];
    const copy = [...timeline.events];
    copy.sort((a, b) => {
      const diff = Date.parse(a.occurredAt) - Date.parse(b.occurredAt);
      return sortOrder === 'desc' ? -diff : diff;
    });
    return copy;
  }, [timeline?.events, sortOrder]);

  useEffect(() => {
    if (!open) return;

    document.body.classList.add('drawer-open');
    closeBtnRef.current?.focus();

    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        onClose();
        return;
      }

      if (e.key === 'Tab' && drawerRef.current) {
        const focusables = drawerRef.current.querySelectorAll<HTMLElement>(
          'button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])',
        );
        if (focusables.length === 0) return;
        const first = focusables[0];
        const last = focusables[focusables.length - 1];

        if (!drawerRef.current.contains(document.activeElement)) {
          e.preventDefault();
          first.focus();
          return;
        }

        if (e.shiftKey && document.activeElement === first) {
          e.preventDefault();
          last.focus();
        } else if (!e.shiftKey && document.activeElement === last) {
          e.preventDefault();
          first.focus();
        }
      }
    };

    document.addEventListener('keydown', handleKeyDown);
    return () => {
      document.body.classList.remove('drawer-open');
      document.removeEventListener('keydown', handleKeyDown);
    };
  }, [open, onClose]);

  if (!open) return null;

  const doc = timeline?.document;
  const counts = timeline?.categoryCounts;

  return (
    <>
      <div className="drawer-overlay print-hide" onClick={onClose} aria-hidden="true" />
      <div
        ref={drawerRef}
        className="drawer"
        role="dialog"
        aria-modal="true"
        aria-labelledby="drawer-doc-heading"
      >
        <div className="drawer-top">
          <div className="print-only">
            <strong>Karta historii umowy — materiał dowodowy do kontroli RIO</strong>
            <br />
            Urząd: {organizationName}
            {timeline ? ` · Wygenerowano: ${formatPolishDateTime(timeline.generatedAt)} (Europe/Warsaw)` : ''}
          </div>

          <div className="drawer-title-row">
            <div style={{ minWidth: 0 }}>
              <span className="drawer-kicker">Karta historii umowy</span>
              <h2 id="drawer-doc-heading" className="drawer-heading">
                {loading && !doc
                  ? 'Ładowanie karty umowy…'
                  : doc?.number ?? (error ? 'Brak danych' : 'Umowa bez numeru')}
              </h2>
              {doc?.title && (
                <div style={{ fontSize: 14, color: 'var(--text)', overflowWrap: 'anywhere' }}>
                  {doc.title}
                </div>
              )}
            </div>
            <button
              ref={closeBtnRef}
              type="button"
              className="drawer-close print-hide"
              aria-label="Zamknij kartę historii umowy"
              onClick={onClose}
            >
              <svg
                width="16"
                height="16"
                viewBox="0 0 16 16"
                fill="none"
                stroke="currentColor"
                strokeWidth="1.8"
                strokeLinecap="round"
                aria-hidden="true"
              >
                <path d="M3.5 3.5l9 9M12.5 3.5l-9 9" />
              </svg>
            </button>
          </div>

          {exportError && (
            <div className="alert-banner print-hide" role="alert">
              <span>{exportError}</span>
            </div>
          )}

          {exportNotice && (
            <div className="warn-banner print-hide" role="status">
              <span>{exportNotice}</span>
            </div>
          )}

          {doc && (
            <>
              <div className="drawer-actions print-hide">
                <button
                  type="button"
                  className="btn btn-primary"
                  onClick={() => window.print()}
                >
                  <svg
                    width="16"
                    height="16"
                    viewBox="0 0 16 16"
                    fill="none"
                    stroke="currentColor"
                    strokeWidth="1.6"
                    strokeLinejoin="round"
                    aria-hidden="true"
                  >
                    <rect x="4" y="1.5" width="8" height="4" />
                    <rect x="1.5" y="5.5" width="13" height="6" rx="1.5" />
                    <rect x="4" y="9.5" width="8" height="5" />
                  </svg>
                  Drukuj
                </button>
                <button
                  type="button"
                  className="btn btn-outline"
                  onClick={onExportCsv}
                  disabled={exporting}
                >
                  {exporting ? 'Eksportowanie…' : 'Eksportuj CSV'}
                </button>
              </div>

              <div className="meta-grid">
                <div className="meta-cell">
                  <span className="meta-label">Kontrahent</span>
                  <span className="meta-value">{doc.contractorName ?? '—'}</span>
                </div>
                <div className="meta-cell">
                  <span className="meta-label">Aktualna wartość brutto</span>
                  <span className="meta-value">{doc.grossValueFormatted ?? '—'}</span>
                </div>
                <div className="meta-cell">
                  <span className="meta-label">Status</span>
                  <span className={getStatusBadgeClass(doc.statusCode)}>{doc.statusLabel}</span>
                </div>
                <div className="meta-cell">
                  <span className="meta-label">Liczba operacji</span>
                  <span className="meta-value">
                    {doc.totalOperations}
                    {doc.annexCount > 0
                      ? ` (w tym ${doc.annexCount} ${pluralizePl(doc.annexCount, 'aneks', 'aneksy', 'aneksów')})`
                      : ''}
                  </span>
                </div>
              </div>

              <div className="cat-row print-hide" role="group" aria-label="Filtruj historię umowy">
                {CATEGORY_OPTIONS.map((opt) => {
                  const cnt = counts ? counts[opt.key] : 0;
                  const active = category === opt.key;
                  return (
                    <button
                      key={opt.key}
                      type="button"
                      className={`cat-pill${active ? ' active' : ''}`}
                      aria-pressed={active}
                      onClick={() => onCategoryChange(opt.key)}
                    >
                      <span>{opt.label}</span>
                      <span className="cat-count">{cnt}</span>
                    </button>
                  );
                })}
              </div>
            </>
          )}
        </div>

        <div className="drawer-scroll" aria-busy={loading}>
          <span className="sr-only" aria-live="polite" aria-atomic="true">
            {loading
              ? 'Ładowanie osi czasu umowy'
              : timeline
                ? `Wyświetlono ${timeline.events.length} ${pluralizePl(timeline.events.length, 'operację', 'operacje', 'operacji')}`
                : ''}
          </span>

          {error && (
            <div className="alert-banner" role="alert">
              <span>{error}</span>
            </div>
          )}

          {loading && !timeline && (
            <div className="empty-box">
              <p>Pobieranie kompletnej osi czasu umowy…</p>
            </div>
          )}

          {timeline && timeline.events.length === 0 && (
            <div className="empty-box">
              <p>Brak operacji w wybranej kategorii dla tej umowy.</p>
            </div>
          )}

          {timeline && timeline.events.length > 0 && (
            <div className="timeline-toolbar print-hide">
              <span className="timeline-toolbar-label">
                Oś czasu · {timeline.events.length}{' '}
                {pluralizePl(timeline.events.length, 'operacja', 'operacje', 'operacji')}
              </span>
              <div className="sort-segment" role="group" aria-label="Kolejność zmian na osi czasu">
                <button
                  type="button"
                  className={`sort-segment-btn${sortOrder === 'desc' ? ' active' : ''}`}
                  aria-pressed={sortOrder === 'desc'}
                  onClick={() => setSortOrder('desc')}
                >
                  Od najnowszych
                </button>
                <button
                  type="button"
                  className={`sort-segment-btn${sortOrder === 'asc' ? ' active' : ''}`}
                  aria-pressed={sortOrder === 'asc'}
                  onClick={() => setSortOrder('asc')}
                >
                  Od najstarszych
                </button>
              </div>
            </div>
          )}

          {timeline &&
            sortedEvents.map((ev, idx) => {
              const dotClass =
                ev.action === 'Deleted'
                  ? 'dot-del'
                  : ev.isViaAnnex || ev.objectType === 'Annex' || ev.objectType === 'AnnexChange'
                    ? 'dot-annex'
                    : ev.objectType === 'CruPublication' || ev.objectType === 'Disclosure'
                      ? 'dot-cru'
                      : '';
              const isLast = idx === sortedEvents.length - 1;

              return (
                <div
                  key={`${ev.correlationId}-${idx}`}
                  className={`timeline-node${ev.indentLevel > 0 ? ' indented' : ''}`}
                >
                  <div className="timeline-rail" aria-hidden="true">
                    <span className={`timeline-dot ${dotClass}`} />
                    {!isLast && <span className="timeline-line" />}
                  </div>

                  <div className="timeline-content">
                    <div className="timeline-meta">
                      <span className="timeline-date">{formatPolishDateTime(ev.occurredAt)}</span>
                      <span aria-hidden="true">·</span>
                      <span>{ev.actor.displayName}</span>
                    </div>

                    <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                      <span className={getObjectTagClass(ev.objectType, ev.isViaAnnex)}>
                        {ev.objectDisplayName ?? ev.objectLabel}
                      </span>
                      <span className={getActionBadgeClass(ev.action)}>{ev.actionLabel}</span>
                    </div>

                    <div className="event-desc">{ev.summary}</div>

                    {ev.changes.length > 0 && (
                      <table className="diff-table">
                        <caption className="sr-only">
                          Zmienione pola dla operacji z {formatPolishDateTime(ev.occurredAt)}
                        </caption>
                        <thead>
                          <tr>
                            <th scope="col" style={{ width: '32%' }}>
                              Pole
                            </th>
                            <th scope="col" style={{ width: '34%' }}>
                              Było
                            </th>
                            <th scope="col" style={{ width: '34%' }}>
                              Po zmianie
                            </th>
                          </tr>
                        </thead>
                        <tbody>
                          {ev.changes.map((ch, cIdx) => (
                            <tr key={`${ch.field}-${cIdx}`}>
                              <td>{ch.fieldLabel}</td>
                              <td>
                                {ch.before === '—' ? (
                                  <span aria-label="brak wartości">—</span>
                                ) : (
                                  ch.before
                                )}
                              </td>
                              <td className="diff-after">
                                {ch.after === '—' ? (
                                  <span aria-label="brak wartości">—</span>
                                ) : (
                                  ch.after
                                )}
                              </td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    )}
                  </div>
                </div>
              );
            })}
        </div>

        {timeline && !error && (
          <div className="drawer-footer">
            <svg
              width="16"
              height="16"
              viewBox="0 0 16 16"
              fill="none"
              stroke={timeline.consistencyStatus === 'Complete' && !timeline.truncated ? '#166534' : '#92400E'}
              strokeWidth="1.6"
              strokeLinecap="round"
              strokeLinejoin="round"
              style={{ flex: 'none', marginTop: 2 }}
              aria-hidden="true"
            >
              <circle cx="8" cy="8" r="6.5" />
              <path d="M5.2 8.2l1.9 1.9 3.7-3.9" />
            </svg>
            <span>
              {timeline.truncated
                ? 'Wyświetlono pierwsze 1 000 operacji (historia ucięta do limitu). '
                : timeline.consistencyStatus !== 'Complete'
                  ? `Status spójności danych: ${timeline.consistencyStatus}. `
                  : 'Dane kompletne (obejmują umowę, aneksy i powiązane dokumenty). '}
              Strefa czasowa: Europe/Warsaw (CET/CEST). Wygenerowano {formatPolishDateTime(timeline.generatedAt)}.
            </span>
          </div>
        )}
      </div>
    </>
  );
}
