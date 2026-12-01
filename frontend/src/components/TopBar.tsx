import { useEffect, useState } from 'react';
import type { OrganizationDto } from '../api/types';
import { formatNumberPl, pluralizePl } from '../utils/formatters';

interface TopBarProps {
  organizations: OrganizationDto[];
  selectedOrgId: string;
  onSelectOrg: (orgId: string) => void;
  onExportCsv: () => void;
  exporting: boolean;
  disabled: boolean;
}

export function TopBar({
  organizations,
  selectedOrgId,
  onSelectOrg,
  onExportCsv,
  exporting,
  disabled,
}: TopBarProps) {
  const [tooltipOpen, setTooltipOpen] = useState(false);

  useEffect(() => {
    if (!tooltipOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setTooltipOpen(false);
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [tooltipOpen]);

  return (
    <header className="topbar print-hide">
      <div className="topbar-inner">
        <div className="brand">
          <svg width="26" height="22" viewBox="0 0 26 22" aria-hidden="true">
            <rect x="0" y="0" width="11" height="6" rx="2" fill="#9B6BFF" />
            <rect x="0" y="3" width="26" height="19" rx="3" fill="#9B6BFF" />
          </svg>
          <span className="brand-name">Publink dokumenty</span>
          <span className="brand-sep" aria-hidden="true" />
          <span className="brand-module">Historia zmian</span>
        </div>

        <div className="topbar-controls">
          <div
            className="mvp-badge-wrap"
            onMouseEnter={() => setTooltipOpen(true)}
            onMouseLeave={() => setTooltipOpen(false)}
          >
            <button
              type="button"
              className="mvp-badge"
              aria-expanded={tooltipOpen}
              aria-describedby={tooltipOpen ? 'mvp-mode-tooltip' : undefined}
              onFocus={() => setTooltipOpen(true)}
              onBlur={() => setTooltipOpen(false)}
              onClick={() => setTooltipOpen((v) => !v)}
            >
              Tryb MVP
            </button>
            {tooltipOpen && (
              <span id="mvp-mode-tooltip" role="tooltip" className="mvp-tooltip">
                W wersji produkcyjnej urząd jest określany automatycznie na podstawie sesji zalogowanego Skarbnika.
              </span>
            )}
          </div>

          <label className="org-field" htmlFor="org-select">
            <span>Urząd</span>
            <select
              id="org-select"
              className="org-select"
              value={selectedOrgId}
              onChange={(e) => onSelectOrg(e.target.value)}
              disabled={organizations.length === 0}
            >
              {organizations.map((org) => (
                <option key={org.id} value={org.id}>
                  {org.displayName} · {formatNumberPl(org.auditEventCount)}{' '}
                  {pluralizePl(org.auditEventCount, 'wpis', 'wpisy', 'wpisów')}
                </option>
              ))}
            </select>
          </label>

          <button
            type="button"
            className="btn btn-outline"
            onClick={onExportCsv}
            disabled={disabled || exporting}
          >
            <svg
              width="16"
              height="16"
              viewBox="0 0 16 16"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.6"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="M8 2v8M4.5 6.5L8 10l3.5-3.5M2.5 13.5h11" />
            </svg>
            {exporting ? 'Eksportowanie…' : 'Eksportuj CSV'}
          </button>
        </div>
      </div>
    </header>
  );
}
