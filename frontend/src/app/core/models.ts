export type Province = 'AB' | 'BC' | 'MB' | 'NB' | 'NL' | 'NS' | 'NT' | 'NU' | 'ON' | 'PE' | 'QC' | 'SK' | 'YT';
export const PROVINCES: Province[] = ['AB', 'BC', 'MB', 'NB', 'NL', 'NS', 'NT', 'NU', 'ON', 'PE', 'QC', 'SK', 'YT'];

export interface Invoice {
  id: string;
  invoiceNumber: string;
  vendorName: string;
  province: Province;
  currency: string;
  subtotal: number;
  gst: number;
  pst: number;
  hst: number;
  total: number;
  dueDate: string;
  status: 'Draft' | 'Approved' | 'Paid' | 'Void';
}

export interface Payment {
  id: string;
  amount: number;
  currency: string;
  reference: string | null;
  receivedOn: string;
  status: 'Unmatched' | 'Matched' | 'NeedsReview';
  matchedInvoiceId: string | null;
  reviewReason: string | null;
}

export interface Dashboard {
  openInvoices: number;
  openAmount: number;
  overdueInvoices: number;
  paymentsNeedingReview: number;
  paidThisMonth: number;
}

export interface TaxBreakdown { subtotal: number; gst: number; pst: number; hst: number; total: number; }

export interface ImportResult {
  imported: number;
  duplicates: number;
  debitsSkipped: number;
  errors: { lineNumber: number; message: string }[];
}

export interface AuditEntry { id: number; actor: string; action: string; entityType: string; entityId: string; at: string; }
