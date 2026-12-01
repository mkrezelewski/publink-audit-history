export type AuditAction =
  | 'Added'
  | 'Modified'
  | 'Deleted'
  | 'Restored'
  | 'CruPublished'
  | 'CruWithdrawn'
  | 'Approved'
  | (string & {});

export type ConsistencyStatus = 'Complete' | 'Partial' | 'Pending' | 'Compensated' | (string & {});

export type DocumentStatusCode = 'Active' | 'Inactive' | 'Deleted' | 'Draft' | 'Other' | (string & {});

export type AuditCategory = 'all' | 'financial' | 'deleted' | 'annex' | 'dates' | 'cru';

export interface OrganizationDto {
  id: string;
  displayName: string;
  hasOfficialName: boolean;
  auditEventCount: number;
  earliestEventAt: string | null;
  latestEventAt: string | null;
}

export interface AuditKpiDto {
  operations: number;
  deletions: number;
  financialChanges: number;
  affectedDocuments: number;
}

export interface CategoryCountsDto {
  all: number;
  financial: number;
  deleted: number;
  annex: number;
  dates: number;
  cru: number;
}

export interface AuditActorDto {
  displayName: string;
  isSystem: boolean;
}

export interface AuditSubjectDto {
  id: string;
  type: string;
  number: string | null;
  title: string | null;
  isDeleted: boolean;
  canOpenTimeline: boolean;
}

export interface AuditFieldChangeDto {
  field: string;
  fieldLabel: string;
  before: string;
  after: string;
}

export interface AuditChangeGroupDto {
  objectType: string;
  objectLabel: string;
  objectDisplayName: string | null;
  action: AuditAction;
  actionLabel: string;
  isViaAnnex: boolean;
  changes: AuditFieldChangeDto[];
}

export interface AuditOperationDto {
  correlationId: string;
  sourceModule: string;
  sourceModuleLabel: string;
  consistencyStatus: ConsistencyStatus;
  consistencyIssue: string | null;
  occurredAt: string;
  actor: AuditActorDto;
  subject: AuditSubjectDto | null;
  action: AuditAction;
  actionLabel: string;
  summary: string;
  preview: string;
  hasDetails: boolean;
  categories: string[];
  changeGroups: AuditChangeGroupDto[];
}

export interface AuditOperationsResponse {
  organizationId: string;
  timezone: string;
  page: number;
  pageSize: number;
  totalCount: number;
  kpi: AuditKpiDto;
  categoryCounts: CategoryCountsDto;
  items: AuditOperationDto[];
}

export interface AuditedDocumentRowDto {
  id: string;
  type: string;
  number: string | null;
  title: string | null;
  contractorName: string | null;
  grossValueFormatted: string | null;
  statusCode: DocumentStatusCode;
  statusLabel: string;
  isDeleted: boolean;
  operationsCount: number;
  deletionsCount: number;
  financialChangesCount: number;
  annexCount: number;
  lastChangedAt: string;
  lastActorName: string;
}

export interface AuditedDocumentsResponse {
  organizationId: string;
  timezone: string;
  page: number;
  pageSize: number;
  totalCount: number;
  items: AuditedDocumentRowDto[];
}

export interface DocumentSummaryDto {
  id: string;
  type: string;
  number: string | null;
  title: string | null;
  contractorName: string | null;
  grossValue: number | null;
  grossValueFormatted: string | null;
  currency: string;
  statusCode: DocumentStatusCode;
  statusLabel: string;
  isDeleted: boolean;
  totalOperations: number;
  annexCount: number;
}

export interface TimelineEventDto {
  correlationId: string;
  sourceModule: string;
  sourceModuleLabel: string;
  consistencyStatus: ConsistencyStatus;
  consistencyIssue: string | null;
  occurredAt: string;
  actor: AuditActorDto;
  indentLevel: number;
  isViaAnnex: boolean;
  objectType: string;
  objectLabel: string;
  objectDisplayName: string | null;
  action: AuditAction;
  actionLabel: string;
  summary: string;
  categories: string[];
  changes: AuditFieldChangeDto[];
}

export interface DocumentTimelineResponse {
  organizationId: string;
  timezone: string;
  generatedAt: string;
  consistencyStatus: ConsistencyStatus;
  truncated: boolean;
  categoryCounts: CategoryCountsDto;
  document: DocumentSummaryDto;
  events: TimelineEventDto[];
}

export interface OperationsQuery {
  organizationId: string;
  from?: string;
  to?: string;
  category: AuditCategory;
  search?: string;
  hideSystem: boolean;
  page: number;
  pageSize: number;
}
