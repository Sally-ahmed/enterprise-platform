import { Approval, FormField, StatusTone } from '@platform/ui-kit';

export const API = '/api/purchase-requests';
export type RequestStatus = 'Draft' | 'InApproval' | 'Approved' | 'Rejected' | 'Returned';
export const STATUSES: RequestStatus[] = ['Draft', 'InApproval', 'Approved', 'Rejected', 'Returned'];

export interface RequestRow {
  id: number;
  number: string;
  title: string;
  department: string;
  amount: number;
  status: RequestStatus;
  requesterId: string;
  requesterName: string;
  justification: string;
  createdAt: string;
}

export interface RequestDetail {
  request: RequestRow;
  version: number;
  canEdit: boolean;
  attachments: { fileId: string; fileName: string; size: number }[];
  approvalId: string | null;
  approval: Approval | null;
}

export interface Summary {
  byStatus: { status: RequestStatus; count: number; amount: number }[];
  byDepartment: { department: string; count: number; amount: number }[];
}

export const DEPARTMENTS = ['IT', 'HR', 'Finance', 'Operations'];
export const DEPARTMENT_OPTIONS = DEPARTMENTS.map((value) => ({ value, text: `department.${value}` }));

export const TONES: Record<RequestStatus, StatusTone> = { Draft: 'neutral', InApproval: 'wait', Approved: 'good', Rejected: 'bad', Returned: 'wait' };

export const FIELDS: FormField[] = [
  { key: 'title', text: 'request.title', type: 'text', required: true, maxLength: 200, wide: true },
  {
    key: 'department', text: 'request.department', type: 'select', required: true,
    options: DEPARTMENT_OPTIONS,
  },
  { key: 'amount', text: 'request.amount', type: 'number', required: true, min: 0.01 },
  { key: 'justification', text: 'request.justification', type: 'textarea', required: true, maxLength: 2000 },
];
