import type {
  AuditCategory,
  AuditedDocumentsResponse,
  AuditOperationsResponse,
  DocumentTimelineResponse,
  OperationsQuery,
  OrganizationDto,
} from './types';

const API_BASE = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? '';

export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

async function parseError(response: Response): Promise<ApiError> {
  try {
    const body = (await response.json()) as { detail?: string; title?: string };
    const message =
      body.detail ||
      body.title ||
      'Nie udało się pobrać danych. Odśwież stronę lub spróbuj ponownie za chwilę.';
    return new ApiError(response.status, message);
  } catch {
    return new ApiError(
      response.status,
      'Nie udało się pobrać danych. Odśwież stronę lub spróbuj ponownie za chwilę.',
    );
  }
}

export async function fetchOrganizations(signal?: AbortSignal): Promise<OrganizationDto[]> {
  const res = await fetch(`${API_BASE}/api/organizations`, {
    headers: { Accept: 'application/json' },
    signal,
  });
  if (!res.ok) throw await parseError(res);
  return (await res.json()) as OrganizationDto[];
}

export async function fetchOperations(
  query: OperationsQuery,
  signal?: AbortSignal,
): Promise<AuditOperationsResponse> {
  const params = new URLSearchParams();
  params.set('organizationId', query.organizationId);
  if (query.from) params.set('from', query.from);
  if (query.to) params.set('to', query.to);
  if (query.category && query.category !== 'all') params.set('category', query.category);
  if (query.search && query.search.trim()) params.set('search', query.search.trim());
  if (query.hideSystem) params.set('hideSystem', 'true');
  params.set('page', String(query.page));
  params.set('pageSize', String(query.pageSize));

  const res = await fetch(`${API_BASE}/api/audit/operations?${params.toString()}`, {
    headers: { Accept: 'application/json' },
    signal,
  });
  if (!res.ok) throw await parseError(res);
  return (await res.json()) as AuditOperationsResponse;
}

export async function fetchAuditedDocuments(
  query: OperationsQuery,
  signal?: AbortSignal,
): Promise<AuditedDocumentsResponse> {
  const params = new URLSearchParams();
  params.set('organizationId', query.organizationId);
  if (query.from) params.set('from', query.from);
  if (query.to) params.set('to', query.to);
  if (query.category && query.category !== 'all') params.set('category', query.category);
  if (query.search && query.search.trim()) params.set('search', query.search.trim());
  if (query.hideSystem) params.set('hideSystem', 'true');
  params.set('page', String(query.page));
  params.set('pageSize', String(query.pageSize));

  const res = await fetch(`${API_BASE}/api/audit/documents?${params.toString()}`, {
    headers: { Accept: 'application/json' },
    signal,
  });
  if (!res.ok) throw await parseError(res);
  return (await res.json()) as AuditedDocumentsResponse;
}

export async function fetchDocumentTimeline(
  organizationId: string,
  documentId: string,
  category: AuditCategory,
  signal?: AbortSignal,
): Promise<DocumentTimelineResponse> {
  const params = new URLSearchParams({ organizationId });
  if (category && category !== 'all') params.set('category', category);

  const res = await fetch(
    `${API_BASE}/api/audit/documents/${encodeURIComponent(documentId)}/timeline?${params.toString()}`,
    {
      headers: { Accept: 'application/json' },
      signal,
    },
  );
  if (!res.ok) throw await parseError(res);
  return (await res.json()) as DocumentTimelineResponse;
}

export async function downloadCsvExport(
  query: Omit<OperationsQuery, 'page' | 'pageSize'>,
  documentId?: string,
): Promise<{ fileName: string; truncated: boolean }> {
  const params = new URLSearchParams();
  params.set('organizationId', query.organizationId);
  if (documentId) params.set('documentId', documentId);
  if (query.from) params.set('from', query.from);
  if (query.to) params.set('to', query.to);
  if (query.category && query.category !== 'all') params.set('category', query.category);
  if (query.search && query.search.trim()) params.set('search', query.search.trim());
  if (query.hideSystem) params.set('hideSystem', 'true');

  const res = await fetch(`${API_BASE}/api/audit/export/csv?${params.toString()}`, {
    headers: { Accept: 'text/csv' },
  });
  if (!res.ok) throw await parseError(res);

  const blob = await res.blob();
  const disposition = res.headers.get('Content-Disposition') ?? '';
  const match = /filename="?([^";]+)"?/i.exec(disposition);
  const fileName = match?.[1] ?? 'historia-zmian-rio.csv';
  const truncated = res.headers.get('X-Export-Truncated') === 'true';

  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 5000);

  return { fileName, truncated };
}
