export interface SessionUser {
  id: string;
  clientId: string;
  email: string;
  fullName: string;
  isClientAdmin: boolean;
  permissions: string[];
}

/** A client the person can work in; someone invited to several picks between them in the top bar. */
export interface ClientChoice {
  id: string;
  name: string;
}

/** What the API returns from login / accept-invite / refresh. */
export interface AuthResult {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  refreshExpiresAt: string;
  user: SessionUser;
  clients?: ClientChoice[] | null;
}

/** What the accept-invitation page shows before asking for anything. */
export interface InvitePreview {
  email: string;
  name: string | null;
  clientName: string;
  companyName: string;
  valid: boolean;
  accountExists: boolean;
}

export interface PortalUser {
  id: string;
  email: string;
  fullName: string;
  isActive: boolean;
  isClientAdmin: boolean;
  invitePending: boolean;
  lastLoginAt: string | null;
  roleIds: string[];
  siteIds: string[];
}

export interface PortalRole {
  id: string;
  name: string;
  description: string | null;
  isBuiltIn: boolean;
  permissions: string[];
}

export interface PermissionInfo {
  key: string;
  module: string;
  description: string;
  /** Whether the signed-in user may hand this permission out. */
  available: boolean;
}

export interface PortalSite {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
}

export type DtrStatus = "Pending" | "Verified" | "SignedOff";
export type StaffingStatus = "Ok" | "Short" | "Over";

export interface DtrAnomaly {
  type: string;
  detail: string | null;
  blocking: boolean;
}

export interface DtrFlag {
  id: string;
  userName: string;
  comment: string;
  at: string;
  resolved: boolean;
}

export interface DtrRow {
  id: string;
  workDate: string;
  siteId: string;
  siteName: string;
  postId: string;
  postName: string;
  guardId: string;
  guardName: string;
  shiftName: string;
  timeIn: string | null;
  timeOut: string | null;
  breakMinutes: number;
  lateMinutes: number;
  undertimeMinutes: number;
  regularHours: number;
  overtimeHours: number;
  nightDiffHours: number;
  holidayHours: number;
  status: DtrStatus;
  anomalies: DtrAnomaly[];
  flags: DtrFlag[];
}

export interface DtrPage {
  rows: DtrRow[];
  total: number;
  totals: { regular: number; overtime: number; nightDiff: number; holiday: number; records: number; anomalies: number };
}

export interface HeadcountRow {
  workDate: string;
  siteId: string;
  siteName: string;
  postId: string;
  postName: string;
  shiftName: string;
  required: number;
  actual: number;
  status: StaffingStatus;
}

export interface DtrPeriod {
  id: string;
  clientId: string;
  siteId: string | null;
  from: string;
  to: string;
  status: "Verified" | "SignedOff";
  verifiedBy: string;
  verifiedAt: string;
  signedOffBy: string | null;
  signedOffAt: string | null;
}

export interface DtrFilters {
  from: string;
  to: string;
  siteId?: string;
  shift?: string;
  guard?: string;
  page: number;
  pageSize: number;
}

export type InvoiceDisplayStatus = "Draft" | "ForReview" | "Approved" | "Issued" | "PartiallyPaid" | "Paid" | "Overdue" | "Voided";

export interface InvoiceSummary {
  id: string;
  memoTotal: number;
  number: string | null;
  displayStatus: InvoiceDisplayStatus;
  periodFrom: string;
  periodTo: string;
  invoiceDate: string;
  dueDate: string;
  total: number;
  amountPaid: number;
  balance: number;
  daysOverdue: number;
  hasFile: boolean;
}

export interface InvoiceLine {
  id: string;
  kind: string;
  description: string;
  quantity: number;
  unitRate: number;
  amount: number;
  reason: string | null;
}

export interface PaymentSummary {
  id: string;
  paymentDate: string;
  amount: number;
  method: string;
  reference: string;
  status: "Pending" | "Confirmed" | "Rejected";
  checkStatus: string;
  receiptNumber: string | null;
  rejectReason: string | null;
  hasProof: boolean;
  allocated: number;
  unallocated: number;
}

export interface InvoiceDetail {
  summary: InvoiceSummary;
  subtotal: number;
  vatAmount: number;
  notes: string | null;
  dtrSummaryRecords: number;
  lines: InvoiceLine[];
  payments: PaymentSummary[];
  memos: { id: string; kind: "Credit" | "Debit"; number: string; memoDate: string; total: number; reason: string }[];
}

export interface InvoicePage {
  rows: InvoiceSummary[];
  total: number;
}

export interface GuardRow {
  guardId: string;
  code: string;
  name: string;
  documents: number;
  nextExpiry: string | null;
  expired: number;
  expiringSoon: number;
}

export interface GuardDocument {
  id: string;
  guardId: string;
  guardName: string;
  kind: string;
  title: string;
  number: string | null;
  expiresOn: string | null;
  status: "NoExpiry" | "Valid" | "ExpiringSoon" | "Expired";
  daysToExpiry: number | null;
  fileName: string;
}

export interface Notice {
  id: string;
  title: string;
  body: string;
  pinned: boolean;
  publishAt: string;
}

export interface MyRating {
  id: string;
  siteId: string | null;
  guardId: string | null;
  targetName: string;
  period: string;
  stars: number;
  comment: string | null;
}

export type ManpowerStatus = "Pending" | "Approved" | "Declined" | "Cancelled";

export interface ManpowerRequest {
  id: string;
  siteName: string;
  kind: "ExtraGuards" | "ScheduleChange";
  fromDate: string;
  toDate: string;
  startTime: string | null;
  endTime: string | null;
  guardsNeeded: number;
  permanent: boolean;
  reason: string;
  details: string | null;
  status: ManpowerStatus;
  decisionNote: string | null;
  createdAt: string;
}

export type DisputeStatus = "Open" | "UnderReview" | "Resolved" | "Declined";

export interface DisputeSummary {
  id: string;
  invoiceId: string;
  invoiceNumber: string;
  status: DisputeStatus;
  disputedAmount: number;
  reason: string;
  raisedBy: string;
  createdAt: string;
  resolvedAt: string | null;
  outcome: string | null;
}

export interface DisputeDetail {
  summary: DisputeSummary;
  lineDescription: string | null;
  comments: { id: string; author: string; fromAgency: boolean; body: string; at: string }[];
}

export interface StatementLine {
  date: string;
  type: string;
  reference: string;
  debit: number;
  credit: number;
  balance: number;
}

export interface Statement {
  clientName: string;
  from: string;
  to: string;
  openingBalance: number;
  lines: StatementLine[];
  closingBalance: number;
}

export interface ClientBalance {
  billed: number;
  paid: number;
  outstanding: number;
  overdue: number;
  credit: number;
}

export interface InviteUserInput {
  email: string;
  fullName: string;
  roleIds: string[];
  siteIds: string[];
  makeClientAdmin: boolean;
}

export interface RoleInput {
  name: string;
  description: string;
  permissions: string[];
}

export interface PortalNotification {
  id: string;
  type: string;
  title: string;
  body: string | null;
  /** Where in the portal it leads, e.g. "/invoices/{id}". */
  link: string | null;
  createdAt: string;
  read: boolean;
}

/** How the agency presents itself to its clients: its company name and logo (sent by HRIS). */
export interface BrandingView {
  name: string;
  /** Same-origin address of the logo, or null when the agency has none (the portal's own mark is shown). */
  logoUrl: string | null;
}

export interface NotificationList {
  unread: number;
  items: PortalNotification[];
}
