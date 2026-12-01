import { Fragment } from 'react';
import type { AuditOperationDto } from '../api/types';
import {
  formatNumberPl,
  formatPolishDateTime,
  getActionBadgeClass,
  pluralizePl,
} from '../utils/formatters';

interface OperationsTableProps {
  items: AuditOperationDto[];
  totalCount: number;
  page: number;
  pageSize: number;
  loading: boolean;
  hasError: boolean;
  expandedKey: string | null;
  onToggleExpand: (key: string) => void;
  onOpenDocument: (documentId: string, triggerEl: HTMLElement) => void;
  onPageChange: (nextPage: number) => void;
  onResetFilters: () => void;
}

export function OperationsTable({
  items,
  totalCount,
  page,
  pageSize,
  loading,
  hasError,
  expandedKey,
  onToggleExpand,
  onOpenDocument,
  onPageChange,
  onResetFilters,
}: OperationsTableProps) {
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));
  const startIdx = totalCount === 0 ? 0 : (page - 1) * pageSize + 1;
  const endIdx = Math.min(page * pageSize, totalCount);

  const visiblePages = buildPageNumbers(page, totalPages);

  return (
    <section className={`table-card${loading ? ' is-loading' : ''}`} aria-busy={loading}>
      {loading && (
        <div className="table-loading-bar" aria-hidden="true" />
      )}
      {loading && items.length > 0 && (
        <div className="table-loading-pill" role="status" aria-live="polite">
          <span className="spinner-sm" aria-hidden="true" />
          <span>Aktualizowanie listy…</span>
        </div>
      )}
      <div
        className="table-scroll"
        tabIndex={0}
        role="region"
        aria-label="Tabela dziennika zmian"
      >
        <table className="audit-table">
          <caption className="sr-only">
            Dziennik operacji zmian na umowach posortowany od najnowszych
          </caption>
          <colgroup>
            <col style={{ width: '165px' }} />
            <col style={{ width: '210px' }} />
            <col style={{ width: '25%' }} />
            <col style={{ width: '31%' }} />
            <col style={{ width: '22%' }} />
            <col style={{ width: '56px' }} />
          </colgroup>
          <thead>
            <tr>
              <th scope="col" title="Strefa czasowa: Europe/Warsaw (CET/CEST)">
                Data zmiany
              </th>
              <th scope="col">Użytkownik</th>
              <th scope="col">Umowa / Dokument</th>
              <th scope="col">Zdarzenie</th>
              <th scope="col">Podgląd zmiany</th>
              <th scope="col">
                <span className="sr-only">Szczegóły</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {items.map((op) => {
              const rowKey = `${op.correlationId}:${op.subject?.id ?? 'none'}`;
              const isExpanded = expandedKey === rowKey;
              const detailId = `detail-${rowKey.replace(/[^a-zA-Z0-9_-]/g, '')}`;
              const totalChanges = op.changeGroups.reduce((acc, g) => acc + g.changes.length, 0);

              return (
                <Fragment key={rowKey}>
                  <tr
                    className={`op-row${op.hasDetails ? ' expandable' : ''}${isExpanded ? ' expanded' : ''}`}
                    onClick={(e) => {
                      if (!op.hasDetails) return;
                      if ((e.target as HTMLElement).closest('button, a')) return;
                      onToggleExpand(rowKey);
                    }}
                  >
                    <td className="date-cell">{formatPolishDateTime(op.occurredAt)}</td>
                    <td className="actor-cell">
                      {op.actor.isSystem ? (
                        <span className="badge badge-gray">{op.actor.displayName}</span>
                      ) : (
                        <span title={op.actor.displayName}>{op.actor.displayName}</span>
                      )}
                    </td>
                    <td>
                      {op.subject ? (
                        <div className="subject-stack">
                          <div className="subject-head">
                            {op.subject.canOpenTimeline ? (
                              <button
                                type="button"
                                className="doc-link-btn"
                                onClick={(e) => onOpenDocument(op.subject!.id, e.currentTarget)}
                              >
                                {op.subject.number ?? 'Umowa bez numeru'}
                              </button>
                            ) : (
                              <>
                                <span className="obj-tag obj-tag-gray">
                                  {getStandaloneTypeLabel(op.subject.type)}
                                </span>
                                <strong style={{ fontSize: 13.5, overflowWrap: 'anywhere' }}>
                                  {op.subject.number ?? 'Dokument bez numeru'}
                                </strong>
                              </>
                            )}
                            {op.subject.isDeleted && (
                              <span className="badge badge-red badge-sm">Usunięta</span>
                            )}
                          </div>
                          {op.subject.title && (
                            <span className="doc-subtitle" title={op.subject.title}>
                              {op.subject.title}
                            </span>
                          )}
                        </div>
                      ) : (
                        <span className="doc-subtitle">Bez przypisanej umowy</span>
                      )}
                    </td>
                    <td>
                      <div className="event-stack">
                        <span className={getActionBadgeClass(op.action)}>{op.actionLabel}</span>
                        <span className="event-desc">{op.summary}</span>
                      </div>
                    </td>
                    <td className="preview-cell">{op.preview}</td>
                    <td className="print-hide">
                      {op.hasDetails && (
                        <button
                          type="button"
                          className="expand-btn"
                          aria-expanded={isExpanded}
                          aria-controls={detailId}
                          aria-label={
                            isExpanded
                              ? `Zwiń szczegóły operacji z ${formatPolishDateTime(op.occurredAt)}`
                              : `Rozwiń szczegóły operacji z ${formatPolishDateTime(op.occurredAt)}`
                          }
                          onClick={() => onToggleExpand(rowKey)}
                        >
                          <svg
                            width="18"
                            height="18"
                            viewBox="0 0 18 18"
                            fill="none"
                            stroke="currentColor"
                            strokeWidth="1.8"
                            strokeLinecap="round"
                            strokeLinejoin="round"
                            aria-hidden="true"
                          >
                            <path d="M5 7l4 4 4-4" />
                          </svg>
                        </button>
                      )}
                    </td>
                  </tr>

                  {isExpanded && op.hasDetails && (
                    <tr id={detailId} className="detail-row">
                      <td colSpan={6}>
                        <div className="detail-panel">
                          <div className="detail-header">
                            <span className="detail-title">Szczegóły zmiany · Było → Po zmianie</span>
                            <span className="detail-meta">
                              {totalChanges}{' '}
                              {pluralizePl(totalChanges, 'zmienione pole', 'zmienione pola', 'zmienionych pól')} · zapis z{' '}
                              {formatPolishDateTime(op.occurredAt)}
                            </span>
                          </div>

                          {op.changeGroups.map((grp, idx) => (
                            <div key={`${grp.objectType}-${idx}`} className="group-block">
                              <div className="group-label">
                                <span>{grp.objectDisplayName ?? grp.objectLabel}</span>
                                {grp.isViaAnnex && (
                                  <span className="badge badge-amber badge-sm">Przez aneks</span>
                                )}
                              </div>
                              <table className="diff-table">
                                <caption className="sr-only">
                                  Zmienione pola dla obiektu {grp.objectDisplayName ?? grp.objectLabel}
                                </caption>
                                <thead>
                                  <tr>
                                    <th scope="col" style={{ width: '28%' }}>
                                      Pole
                                    </th>
                                    <th scope="col" style={{ width: '36%' }}>
                                      Było
                                    </th>
                                    <th scope="col" style={{ width: '36%' }}>
                                      Po zmianie
                                    </th>
                                  </tr>
                                </thead>
                                <tbody>
                                  {grp.changes.map((ch, cIdx) => (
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
                            </div>
                          ))}

                          {op.subject?.canOpenTimeline && (
                            <div>
                              <button
                                type="button"
                                className="btn btn-subtle"
                                onClick={(e) => onOpenDocument(op.subject!.id, e.currentTarget)}
                              >
                                Otwórz kartę historii umowy
                              </button>
                            </div>
                          )}
                        </div>
                      </td>
                    </tr>
                  )}
                </Fragment>
              );
            })}
          </tbody>
        </table>

        {loading && items.length === 0 && (
          <div className="empty-box" role="status" aria-live="polite">
            <div className="empty-loading-row">
              <span className="spinner-sm" aria-hidden="true" />
              <span>Ładowanie dziennika zmian…</span>
            </div>
          </div>
        )}

        {!loading && !hasError && items.length === 0 && (
          <div className="empty-box">
            <h2>Brak operacji dla wybranych filtrów</h2>
            <p>Zmień zakres dat, kategorię lub wyczyść wyszukiwanie.</p>
            <button type="button" className="btn btn-subtle" onClick={onResetFilters}>
              Wyczyść filtry
            </button>
          </div>
        )}
      </div>

      {!(loading && items.length === 0) && (
        <div className="pagination-bar">
          <span aria-live="polite" aria-atomic="true">
            {hasError
              ? 'Nie udało się załadować wyników'
              : totalCount === 0
                ? 'Brak operacji dla wybranych filtrów'
                : `Wyświetlono ${formatNumberPl(startIdx)}–${formatNumberPl(endIdx)} z ${formatNumberPl(totalCount)} operacji`}
          </span>

          {totalPages > 1 && (
            <nav className="pagination-nav print-hide" aria-label="Stronicowanie">
              <button
                type="button"
                className="page-btn"
                disabled={page <= 1 || loading}
                onClick={() => onPageChange(page - 1)}
              >
                Poprzednia
              </button>

              {visiblePages.map((pg, idx) =>
                pg === 'ellipsis' ? (
                  <span key={`el-${idx}`} aria-hidden="true" style={{ padding: '0 4px' }}>
                    …
                  </span>
                ) : (
                  <button
                    key={pg}
                    type="button"
                    className="page-btn"
                    aria-label={`Strona ${pg}`}
                    aria-current={pg === page ? 'page' : undefined}
                    disabled={loading}
                    onClick={() => onPageChange(pg)}
                  >
                    {pg}
                  </button>
                ),
              )}

              <button
                type="button"
                className="page-btn"
                disabled={page >= totalPages || loading}
                onClick={() => onPageChange(page + 1)}
              >
                Następna
              </button>
            </nav>
          )}
        </div>
      )}
    </section>
  );
}

function getStandaloneTypeLabel(type: string): string {
  switch (type) {
    case 'Invoice':
      return 'Faktura';
    case 'File':
      return 'Załącznik';
    case 'Contractor':
      return 'Kontrahent';
    case 'Representative':
      return 'Reprezentant';
    default:
      return 'Dokument';
  }
}

function buildPageNumbers(current: number, total: number): Array<number | 'ellipsis'> {
  if (total <= 7) {
    return Array.from({ length: total }, (_, i) => i + 1);
  }
  const pages: Array<number | 'ellipsis'> = [1];
  const left = Math.max(2, current - 1);
  const right = Math.min(total - 1, current + 1);
  if (left > 2) pages.push('ellipsis');
  for (let p = left; p <= right; p++) pages.push(p);
  if (right < total - 1) pages.push('ellipsis');
  pages.push(total);
  return pages;
}
