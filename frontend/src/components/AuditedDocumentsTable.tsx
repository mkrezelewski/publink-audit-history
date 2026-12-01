import type { AuditedDocumentRowDto } from '../api/types';
import {
  formatNumberPl,
  formatPolishDateTime,
  pluralizePl,
} from '../utils/formatters';

interface AuditedDocumentsTableProps {
  items: AuditedDocumentRowDto[];
  totalCount: number;
  page: number;
  pageSize: number;
  loading: boolean;
  hasError: boolean;
  onOpenDocument: (documentId: string, triggerEl: HTMLElement) => void;
  onPageChange: (nextPage: number) => void;
  onResetFilters: () => void;
}

export function AuditedDocumentsTable({
  items,
  totalCount,
  page,
  pageSize,
  loading,
  hasError,
  onOpenDocument,
  onPageChange,
  onResetFilters,
}: AuditedDocumentsTableProps) {
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));
  const startIdx = totalCount === 0 ? 0 : (page - 1) * pageSize + 1;
  const endIdx = Math.min(page * pageSize, totalCount);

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
        aria-label="Tabela umów ze zmianami"
      >
        <table className="audit-table">
          <caption className="sr-only">
            Lista umów posiadających zmiany w wybranym okresie posortowana od ostatnio modyfikowanych
          </caption>
          <colgroup>
            <col style={{ width: '30%' }} />
            <col style={{ width: '18%' }} />
            <col style={{ width: '13%' }} />
            <col style={{ width: '21%' }} />
            <col style={{ width: '18%' }} />
          </colgroup>
          <thead>
            <tr>
              <th scope="col">Umowa / Dokument</th>
              <th scope="col">Kontrahent</th>
              <th scope="col">Wartość brutto</th>
              <th scope="col">Zakres zmian w okresie</th>
              <th scope="col" title="Strefa czasowa: Europe/Warsaw (CET/CEST)">
                Ostatnia zmiana (czas polski)
              </th>
            </tr>
          </thead>
          <tbody>
            {items.map((doc) => (
              <tr key={doc.id} className="op-row">
                <td>
                  <div className="subject-stack">
                    <div className="subject-head">
                      <button
                        type="button"
                        className="doc-link-btn"
                        onClick={(e) => onOpenDocument(doc.id, e.currentTarget)}
                      >
                        {doc.number ?? `Umowa #${doc.id.slice(0, 8)}`}
                      </button>
                      {doc.isDeleted && (
                        <span className="badge badge-red badge-sm">Usunięta</span>
                      )}
                    </div>
                    {doc.title && (
                      <span className="doc-subtitle" title={doc.title}>
                        {doc.title}
                      </span>
                    )}
                  </div>
                </td>
                <td className="preview-cell">{doc.contractorName ?? '—'}</td>
                <td className="date-cell">{doc.grossValueFormatted ?? '—'}</td>
                <td>
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, alignItems: 'center' }}>
                    <span className="badge badge-blue">
                      {doc.operationsCount}{' '}
                      {pluralizePl(doc.operationsCount, 'operacja', 'operacje', 'operacji')}
                    </span>
                    {doc.deletionsCount > 0 && (
                      <span className="badge badge-red">
                        {doc.deletionsCount}{' '}
                        {pluralizePl(doc.deletionsCount, 'usunięcie', 'usunięcia', 'usunięć')}
                      </span>
                    )}
                    {doc.financialChangesCount > 0 && (
                      <span className="badge badge-amber">
                        Finanse: {doc.financialChangesCount}
                      </span>
                    )}
                    {doc.annexCount > 0 && (
                      <span className="badge badge-gray">
                        {doc.annexCount}{' '}
                        {pluralizePl(doc.annexCount, 'aneks', 'aneksy', 'aneksów')}
                      </span>
                    )}
                  </div>
                </td>
                <td>
                  <div className="date-cell">{formatPolishDateTime(doc.lastChangedAt)}</div>
                  <div className="doc-subtitle" title={doc.lastActorName}>
                    {doc.lastActorName}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>

        {loading && items.length === 0 && (
          <div className="empty-box" role="status" aria-live="polite">
            <div className="empty-loading-row">
              <span className="spinner-sm" aria-hidden="true" />
              <span>Ładowanie listy umów ze zmianami…</span>
            </div>
          </div>
        )}

        {!loading && !hasError && items.length === 0 && (
          <div className="empty-box">
            <h2>Brak umów dla wybranych filtrów</h2>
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
              ? 'Nie udało się załadować listy umów'
              : totalCount === 0
                ? 'Brak umów dla wybranych filtrów'
                : `Wyświetlono ${formatNumberPl(startIdx)}–${formatNumberPl(endIdx)} z ${formatNumberPl(totalCount)} umów`}
          </span>

          {totalPages > 1 && (
            <nav className="pagination-nav print-hide" aria-label="Stronicowanie umów">
              <button
                type="button"
                className="page-btn"
                disabled={page <= 1 || loading}
                onClick={() => onPageChange(page - 1)}
              >
                Poprzednia
              </button>
              <span style={{ fontSize: 13, fontWeight: 600, padding: '0 6px' }}>
                Strona {page} z {totalPages}
              </span>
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
