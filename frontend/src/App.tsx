import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  downloadCsvExport,
  fetchAuditedDocuments,
  fetchDocumentTimeline,
  fetchOperations,
  fetchOrganizations,
} from './api/auditApi';
import type {
  AuditCategory,
  AuditedDocumentsResponse,
  AuditOperationsResponse,
  DocumentTimelineResponse,
  OrganizationDto,
} from './api/types';
import { AuditedDocumentsTable } from './components/AuditedDocumentsTable';
import { ContractTimelineDrawer } from './components/ContractTimelineDrawer';
import { OperationsTable } from './components/OperationsTable';
import { TopBar } from './components/TopBar';
import {
  CATEGORY_OPTIONS,
  type DatePreset,
  PRESET_OPTIONS,
  formatNumberPl,
  getPresetRange,
} from './utils/formatters';

const MAX_DATE_SPAN_DAYS = 1096;

function validateCustomDates(from: string, to: string): string | null {
  if (!from || !to) return null;
  if (from > to) {
    return 'Data początkowa nie może być późniejsza niż data końcowa.';
  }
  const diffDays = Math.round((Date.parse(to) - Date.parse(from)) / 86_400_000);
  if (diffDays > MAX_DATE_SPAN_DAYS) {
    return 'Maksymalny zakres raportu to 3 lata budżetowe (1096 dni).';
  }
  return null;
}

export function App() {
  const [organizations, setOrganizations] = useState<OrganizationDto[]>([]);
  const [orgsLoading, setOrgsLoading] = useState<boolean>(true);
  const [selectedOrgId, setSelectedOrgId] = useState<string>('');
  const [orgsError, setOrgsError] = useState<string | null>(null);
  const [orgsRetryTick, setOrgsRetryTick] = useState<number>(0);

  const [preset, setPreset] = useState<DatePreset>('all');
  const [customFrom, setCustomFrom] = useState<string>('2025-01-01');
  const [customTo, setCustomTo] = useState<string>('2025-12-31');
  const [category, setCategory] = useState<AuditCategory>('all');
  const [searchInput, setSearchInput] = useState<string>('');
  const [debouncedSearch, setDebouncedSearch] = useState<string>('');
  const [hideSystem, setHideSystem] = useState<boolean>(false);
  const [activeTab, setActiveTab] = useState<'operations' | 'documents'>('operations');
  const [page, setPage] = useState<number>(1);
  const [docsPage, setDocsPage] = useState<number>(1);
  const pageSize = 20;

  const [opsData, setOpsData] = useState<AuditOperationsResponse | null>(null);
  const [opsLoading, setOpsLoading] = useState<boolean>(false);
  const [opsError, setOpsError] = useState<string | null>(null);

  const [docsData, setDocsData] = useState<AuditedDocumentsResponse | null>(null);
  const [docsLoading, setDocsLoading] = useState<boolean>(false);
  const [docsError, setDocsError] = useState<string | null>(null);

  const [retryTick, setRetryTick] = useState<number>(0);
  const [expandedKey, setExpandedKey] = useState<string | null>(null);

  // Drawer state
  const [drawerDocId, setDrawerDocId] = useState<string | null>(null);
  const [drawerCategory, setDrawerCategory] = useState<AuditCategory>('all');
  const [timeline, setTimeline] = useState<DocumentTimelineResponse | null>(null);
  const [timelineLoading, setTimelineLoading] = useState<boolean>(false);
  const [timelineError, setTimelineError] = useState<string | null>(null);
  const drawerTriggerRef = useRef<HTMLElement | null>(null);
  const prevDrawerDocIdRef = useRef<string | null>(null);

  // Export state
  const [exporting, setExporting] = useState<boolean>(false);
  const [exportError, setExportError] = useState<string | null>(null);
  const [exportNotice, setExportNotice] = useState<string | null>(null);

  // Load organizations on mount or retry
  useEffect(() => {
    const controller = new AbortController();
    setOrgsLoading(true);
    setOrgsError(null);

    fetchOrganizations(controller.signal)
      .then((orgs) => {
        setOrganizations(orgs);
        setOrgsLoading(false);
        if (orgs.length > 0) {
          setSelectedOrgId((prev) => prev || orgs[0].id);
        }
      })
      .catch((err: unknown) => {
        if (err instanceof DOMException && err.name === 'AbortError') return;
        setOrgsLoading(false);
        setOrgsError(
          err instanceof Error
            ? err.message
            : 'Nie udało się pobrać listy urzędów. Odśwież stronę.',
        );
      });
    return () => controller.abort();
  }, [orgsRetryTick]);

  // Debounce search input ONLY when value actually changed
  useEffect(() => {
    if (searchInput === debouncedSearch) return;
    const t = window.setTimeout(() => {
      setDebouncedSearch(searchInput);
      setPage(1);
    }, 250);
    return () => window.clearTimeout(t);
  }, [searchInput, debouncedSearch]);

  const dateValidationError = useMemo(
    () => (preset === 'custom' ? validateCustomDates(customFrom, customTo) : null),
    [preset, customFrom, customTo],
  );

  const effectiveRange = useMemo(() => {
    if (preset === 'custom') {
      return {
        from: customFrom || undefined,
        to: customTo || undefined,
        label:
          customFrom && customTo
            ? `${customFrom} – ${customTo}`
            : 'Własny zakres dat',
      };
    }
    return getPresetRange(preset);
  }, [preset, customFrom, customTo]);

  // Load operations with AbortController (prevents race conditions on rapid filter changes)
  useEffect(() => {
    if (!selectedOrgId || dateValidationError) return;

    const controller = new AbortController();
    setOpsLoading(true);
    setOpsError(null);
    setExpandedKey(null);

    fetchOperations(
      {
        organizationId: selectedOrgId,
        from: effectiveRange.from,
        to: effectiveRange.to,
        category,
        search: debouncedSearch,
        hideSystem,
        page,
        pageSize,
      },
      controller.signal,
    )
      .then((res) => {
        setOpsData(res);
        setOpsLoading(false);
      })
      .catch((err: unknown) => {
        if (err instanceof DOMException && err.name === 'AbortError') return;
        setOpsData(null);
        setOpsError(
          err instanceof Error
            ? err.message
            : 'Nie udało się pobrać dziennika zmian. Spróbuj ponownie.',
        );
        setOpsLoading(false);
      });

    return () => controller.abort();
  }, [
    selectedOrgId,
    effectiveRange.from,
    effectiveRange.to,
    dateValidationError,
    category,
    debouncedSearch,
    hideSystem,
    page,
    retryTick,
  ]);

  // Load audited documents when "Umowy ze zmianami" tab is active
  useEffect(() => {
    if (activeTab !== 'documents' || !selectedOrgId || dateValidationError) return;

    const controller = new AbortController();
    setDocsLoading(true);
    setDocsError(null);

    fetchAuditedDocuments(
      {
        organizationId: selectedOrgId,
        from: effectiveRange.from,
        to: effectiveRange.to,
        category,
        search: debouncedSearch,
        hideSystem,
        page: docsPage,
        pageSize,
      },
      controller.signal,
    )
      .then((res) => {
        setDocsData(res);
        setDocsLoading(false);
      })
      .catch((err: unknown) => {
        if (err instanceof DOMException && err.name === 'AbortError') return;
        setDocsData(null);
        setDocsError(
          err instanceof Error
            ? err.message
            : 'Nie udało się pobrać listy umów ze zmianami. Spróbuj ponownie.',
        );
        setDocsLoading(false);
      });

    return () => controller.abort();
  }, [
    activeTab,
    selectedOrgId,
    effectiveRange.from,
    effectiveRange.to,
    dateValidationError,
    category,
    debouncedSearch,
    hideSystem,
    docsPage,
    retryTick,
  ]);

  // Load drawer timeline with AbortController
  useEffect(() => {
    if (!drawerDocId || !selectedOrgId) return;

    const controller = new AbortController();
    setTimelineLoading(true);
    setTimelineError(null);

    fetchDocumentTimeline(selectedOrgId, drawerDocId, drawerCategory, controller.signal)
      .then((res) => {
        setTimeline(res);
        setTimelineLoading(false);
      })
      .catch((err: unknown) => {
        if (err instanceof DOMException && err.name === 'AbortError') return;
        setTimeline(null);
        setTimelineError(
          err instanceof Error
            ? err.message
            : 'Nie udało się pobrać historii dokumentu.',
        );
        setTimelineLoading(false);
      });

    return () => controller.abort();
  }, [drawerDocId, selectedOrgId, drawerCategory]);

  // Restore focus AFTER React removes `inert` from main view
  useEffect(() => {
    if (prevDrawerDocIdRef.current !== null && drawerDocId === null) {
      const trigger = drawerTriggerRef.current;
      if (trigger && document.contains(trigger)) {
        trigger.focus();
      }
    }
    prevDrawerDocIdRef.current = drawerDocId;
  }, [drawerDocId]);

  const selectedOrg = organizations.find((o) => o.id === selectedOrgId);

  const handleSelectOrg = (orgId: string) => {
    setSelectedOrgId(orgId);
    setOpsData(null);
    setOpsError(null);
    setDocsData(null);
    setDocsError(null);
    setExportNotice(null);
    setExportError(null);
    setPage(1);
    setDocsPage(1);
    setExpandedKey(null);
    setDrawerDocId(null);
    setTimeline(null);
  };

  const handleOpenDocument = useCallback((docId: string, triggerEl: HTMLElement) => {
    drawerTriggerRef.current = triggerEl;
    setDrawerCategory('all');
    setTimeline(null);
    setExportError(null);
    setExportNotice(null);
    setDrawerDocId(docId);
  }, []);

  const handleCloseDrawer = useCallback(() => {
    setDrawerDocId(null);
  }, []);

  const handleResetFilters = () => {
    setPreset('all');
    setCategory('all');
    setSearchInput('');
    setDebouncedSearch('');
    setHideSystem(false);
    setPage(1);
    setDocsPage(1);
  };

  const handleExportCsv = async (documentId?: string) => {
    if (!selectedOrgId || exporting || (!documentId && dateValidationError)) return;
    setExporting(true);
    setExportError(null);
    setExportNotice(null);
    try {
      // For single-contract export from drawer, do NOT leak main view's from/to/hideSystem filters
      const result = await downloadCsvExport(
        documentId
          ? {
              organizationId: selectedOrgId,
              category: drawerCategory,
              hideSystem: false,
            }
          : {
              organizationId: selectedOrgId,
              from: effectiveRange.from,
              to: effectiveRange.to,
              category,
              search: debouncedSearch,
              hideSystem,
            },
        documentId,
      );
      if (result.truncated) {
        setExportNotice(
          'Raport CSV został ograniczony do limitu (5 000 operacji / 25 000 wierszy). Zawęź zakres dat, aby pobrać pełne dane.',
        );
      }
    } catch (err: unknown) {
      setExportError(
        err instanceof Error
          ? err.message
          : 'Nie udało się wygenerować pliku CSV. Spróbuj ponownie.',
      );
    } finally {
      setExporting(false);
    }
  };

  const isLoadingAny = orgsLoading || opsLoading;
  const kpi = opsData?.kpi;
  const catCounts = opsData?.categoryCounts ?? {
    all: 0,
    financial: 0,
    deleted: 0,
    annex: 0,
    dates: 0,
    cru: 0,
  };

  return (
    <>
      <div data-screen-main="1" inert={drawerDocId !== null}>
        <TopBar
          organizations={organizations}
          selectedOrgId={selectedOrgId}
          onSelectOrg={handleSelectOrg}
          onExportCsv={() => void handleExportCsv()}
          exporting={exporting}
          disabled={!selectedOrgId || Boolean(dateValidationError)}
        />

        <main className="main-container">
          <div className="page-title-row">
            <div>
              <h1 className="page-title">Dziennik zmian</h1>
              <div className="page-subtitle">
                {selectedOrg
                  ? `${selectedOrg.displayName} · ${effectiveRange.label}${
                      selectedOrg.earliestEventAt && selectedOrg.latestEventAt
                        ? ` (dostępne dane: ${new Intl.DateTimeFormat('pl-PL', { timeZone: 'Europe/Warsaw' }).format(new Date(selectedOrg.earliestEventAt))} – ${new Intl.DateTimeFormat('pl-PL', { timeZone: 'Europe/Warsaw' }).format(new Date(selectedOrg.latestEventAt))})`
                        : ''
                    }`
                  : orgsLoading
                    ? 'Ładowanie listy urzędów…'
                    : 'Wybierz urząd'}
              </div>
            </div>
          </div>

          {(orgsError || opsError || (exportError && !drawerDocId)) && (
            <div className="alert-banner" role="alert">
              <span>{orgsError ?? opsError ?? exportError}</span>
              <button
                type="button"
                className="btn btn-subtle"
                onClick={() => {
                  setExportError(null);
                  if (orgsError) {
                    setOrgsRetryTick((t) => t + 1);
                  } else {
                    setRetryTick((t) => t + 1);
                  }
                }}
              >
                Spróbuj ponownie
              </button>
            </div>
          )}

          {exportNotice && !drawerDocId && (
            <div className="warn-banner" role="status">
              <span>{exportNotice}</span>
              <button
                type="button"
                className="btn btn-subtle"
                onClick={() => setExportNotice(null)}
              >
                Zamknij
              </button>
            </div>
          )}

          {/* 4 KPI Summary Cards */}
          <section className="kpi-grid" aria-label="Podsumowanie okresu">
            <div className="kpi-card">
              <span className="kpi-label">Operacje w okresie</span>
              <span className="kpi-value">{kpi ? formatNumberPl(kpi.operations) : '—'}</span>
            </div>
            <div className="kpi-card kpi-del">
              <span className="kpi-label">Usunięcia</span>
              <span className="kpi-value">{kpi ? formatNumberPl(kpi.deletions) : '—'}</span>
            </div>
            <div className="kpi-card kpi-fin">
              <span className="kpi-label">Zmiany finansowe</span>
              <span className="kpi-value">{kpi ? formatNumberPl(kpi.financialChanges) : '—'}</span>
            </div>
            <div className="kpi-card">
              <span className="kpi-label">Umowy ze zmianami</span>
              <span className="kpi-value">{kpi ? formatNumberPl(kpi.affectedDocuments) : '—'}</span>
            </div>
          </section>

          {/* Filters */}
          <section className="filter-card print-hide" aria-label="Filtry dziennika zmian">
            <div className="filter-row">
              <div className="search-box">
                <label htmlFor="audit-search" className="sr-only">
                  Szukaj po numerze umowy, przedmiocie, kontrahencie lub użytkowniku
                </label>
                <svg
                  className="search-icon"
                  width="18"
                  height="18"
                  viewBox="0 0 18 18"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="1.8"
                  strokeLinecap="round"
                  aria-hidden="true"
                >
                  <circle cx="8" cy="8" r="5.5" />
                  <path d="M12.2 12.2L16 16" />
                </svg>
                <input
                  id="audit-search"
                  type="search"
                  className="search-input"
                  value={searchInput}
                  onChange={(e) => setSearchInput(e.target.value)}
                  maxLength={200}
                  placeholder="Szukaj po numerze umowy, przedmiocie, kontrahencie lub użytkowniku…"
                />
              </div>

              <div className="preset-group" role="group" aria-label="Zakres dat">
                {PRESET_OPTIONS.map((p) => {
                  const active = preset === p.key;
                  return (
                    <button
                      key={p.key}
                      type="button"
                      className={`preset-btn${active ? ' active' : ''}`}
                      aria-pressed={active}
                      onClick={() => {
                        setPreset(p.key);
                        setPage(1);
                      }}
                    >
                      {p.label}
                    </button>
                  );
                })}
              </div>

              <label className="checkbox-label">
                <input
                  type="checkbox"
                  checked={hideSystem}
                  onChange={(e) => {
                    setHideSystem(e.target.checked);
                    setPage(1);
                  }}
                />
                <span>Ukryj akcje systemowe</span>
              </label>
            </div>

            {preset === 'custom' && (
              <div className="custom-date-row">
                <label className="date-field" htmlFor="date-from">
                  <span>Od</span>
                  <input
                    id="date-from"
                    type="date"
                    className="date-input"
                    value={customFrom}
                    max={customTo || undefined}
                    aria-invalid={Boolean(dateValidationError)}
                    onChange={(e) => {
                      setCustomFrom(e.target.value);
                      setPage(1);
                    }}
                  />
                </label>
                <label className="date-field" htmlFor="date-to">
                  <span>Do</span>
                  <input
                    id="date-to"
                    type="date"
                    className="date-input"
                    value={customTo}
                    min={customFrom || undefined}
                    aria-invalid={Boolean(dateValidationError)}
                    onChange={(e) => {
                      setCustomTo(e.target.value);
                      setPage(1);
                    }}
                  />
                </label>
                {dateValidationError && (
                  <span className="inline-error" role="alert">
                    {dateValidationError}
                  </span>
                )}
              </div>
            )}

            <div className="cat-row" role="group" aria-label="Kategoria zdarzeń">
              <span className="cat-title">Kategoria:</span>
              {CATEGORY_OPTIONS.map((opt) => {
                const active = category === opt.key;
                const count = catCounts[opt.key];
                return (
                  <button
                    key={opt.key}
                    type="button"
                    className={`cat-pill${active ? ' active' : ''}`}
                    aria-pressed={active}
                    onClick={() => {
                      setCategory(opt.key);
                      setPage(1);
                    }}
                  >
                    <span>{opt.label}</span>
                    <span className="cat-count">{kpi ? formatNumberPl(count) : '—'}</span>
                  </button>
                );
              })}
            </div>
          </section>

          <div className="view-tabs print-hide" role="tablist" aria-label="Widok dziennika">
            <button
              type="button"
              role="tab"
              id="tab-operations"
              aria-selected={activeTab === 'operations'}
              aria-controls="panel-operations"
              className="view-tab"
              onClick={() => setActiveTab('operations')}
            >
              <span>Dziennik zmian</span>
              <span className="view-tab-count">
                {opsData ? formatNumberPl(opsData.totalCount) : '—'}
              </span>
            </button>
            <button
              type="button"
              role="tab"
              id="tab-documents"
              aria-selected={activeTab === 'documents'}
              aria-controls="panel-documents"
              className="view-tab"
              onClick={() => {
                setActiveTab('documents');
                setDocsPage(1);
              }}
            >
              <span>Umowy ze zmianami</span>
              <span className="view-tab-count">
                {kpi ? formatNumberPl(kpi.affectedDocuments) : '—'}
              </span>
            </button>
          </div>

          {activeTab === 'operations' ? (
            <div id="panel-operations" role="tabpanel" aria-labelledby="tab-operations">
              <OperationsTable
                items={opsData?.items ?? []}
                totalCount={opsData?.totalCount ?? 0}
                page={page}
                pageSize={pageSize}
                loading={isLoadingAny}
                hasError={Boolean(orgsError || opsError || dateValidationError)}
                expandedKey={expandedKey}
                onToggleExpand={(k) => setExpandedKey((prev) => (prev === k ? null : k))}
                onOpenDocument={handleOpenDocument}
                onPageChange={(p) => {
                  setPage(p);
                  setExpandedKey(null);
                }}
                onResetFilters={handleResetFilters}
              />
            </div>
          ) : (
            <div id="panel-documents" role="tabpanel" aria-labelledby="tab-documents">
              <AuditedDocumentsTable
                items={docsData?.items ?? []}
                totalCount={docsData?.totalCount ?? 0}
                page={docsPage}
                pageSize={pageSize}
                loading={orgsLoading || docsLoading}
                hasError={Boolean(orgsError || docsError || dateValidationError)}
                onOpenDocument={handleOpenDocument}
                onPageChange={setDocsPage}
                onResetFilters={handleResetFilters}
              />
            </div>
          )}
        </main>
      </div>

      <ContractTimelineDrawer
        open={drawerDocId !== null}
        organizationName={selectedOrg?.displayName ?? ''}
        timeline={timeline}
        loading={timelineLoading}
        error={timelineError}
        exportError={exportError}
        exportNotice={exportNotice}
        category={drawerCategory}
        onCategoryChange={setDrawerCategory}
        onClose={handleCloseDrawer}
        onExportCsv={() => void handleExportCsv(drawerDocId ?? undefined)}
        exporting={exporting}
      />
    </>
  );
}

export default App;
