export interface PagedResult<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export type ApprovalDecision = 'Approve' | 'Reject' | 'Return';
export type ApprovalStatus = 'Pending' | 'Approved' | 'Rejected' | 'Returned';

export interface ApprovalStep {
  order: number;
  nameEn: string;
  nameAr: string;
  assigneeName: string | null;
  assigneeRole: string | null;
  decision: ApprovalDecision | null;
  decidedBy: string | null;
  decidedAt: string | null;
  comment: string | null;
}

export interface Approval {
  id: string;
  application: string;
  reference: string;
  title: string;
  link: string | null;
  requester: { id: string; name: string; email: string | null };
  status: ApprovalStatus;
  currentStep: number;
  version: number;
  createdAt: string;
  completedAt: string | null;
  steps: ApprovalStep[];
  canDecide: boolean;
}

export interface UploadedFile {
  id: string;
  fileName: string;
  size: number;
}
