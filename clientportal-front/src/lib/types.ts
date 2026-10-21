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
  /** Regular, RestDay, Legal, Special, DoubleLegal, RestLegal, RestSpecial or RestDoubleLegal. */
  dayType: string;
  absent: boolean;
  leaveHours: number;
  leaveType: string | null;
  deploymentRole: string | null;
  eventTag: string | null;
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
  /** Set for invoices billed with a billing format: they have a full billing packet (PDF) and may carry attachments. */
  referenceNo: string | null;
  arrangementId: string | null;
  attachments: number;
}

export interface InvoiceAttachment {
  id: string;
  category: string;
  title: string;
  fileName: string;
  contentType: string;
  uploadedAt: string;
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
  /** When the agency's answer is due; null for older disputes. */
  dueBy: string | null;
  resolution: DisputeResolution | null;
  timeLogLabel: string | null;
}

export type DisputeResolution = "Declined" | "NoChange" | "CreditMemo" | "DebitMemo" | "NextCycleAdjustment" | "VoidAndRebill";

/** A time log an invoice was billed from, for disputing one guard on one day. */
export interface InvoiceTimeLog {
  recordId: string;
  date: string;
  guard: string;
  shift: string;
  site: string;
  regular: number;
  overtime: number;
  lateMinutes: number;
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

// ---- live attendance ----

export type ShiftPhase = "Upcoming" | "InProgress" | "Ended";
export type GuardLiveStatus = "OnDuty" | "Late" | "Undertime" | "OffDuty";

export interface LiveTiles {
  required: number;
  present: number;
  onDuty: number;
  late: number;
  undertime: number;
  notYetIn: number;
  absent: number;
  short: number;
  /** Share of the people needed on started shifts who clocked in (0–1); null before any shift starts. */
  fillRate: number | null;
}

export interface LiveGuard {
  guardId: string;
  guardName: string;
  role: string | null;
  status: GuardLiveStatus;
  in: string;
  out: string | null;
  lateMinutes: number;
  undertimeMinutes: number;
}

export interface LiveShift {
  shiftId: string;
  siteId: string;
  siteName: string;
  postId: string;
  postName: string;
  position: string | null;
  shiftName: string;
  workDate: string;
  start: string | null;
  end: string | null;
  phase: ShiftPhase;
  required: number;
  present: number;
  onDuty: number;
  late: number;
  undertime: number;
  notYetIn: number;
  absent: number;
  short: number;
  guards: LiveGuard[];
}

export interface LiveSiteShift {
  siteId: string;
  siteName: string;
  shiftName: string;
  required: number;
  present: number;
  onDuty: number;
  short: number;
}

export interface LiveMissing {
  guardId: string;
  guardName: string;
  postId: string;
  postName: string;
  siteName: string;
  role: string;
  absent: boolean;
}

export interface LivePunch {
  id: string;
  at: string;
  guardName: string;
  siteName: string;
  postName: string | null;
  source: string;
  device: string | null;
}

export interface LiveToday {
  clientId: string;
  date: string;
  asOf: string;
  hasPlan: boolean;
  tiles: LiveTiles;
  bySiteShift: LiveSiteShift[];
  shifts: LiveShift[];
  missing: LiveMissing[];
  log: LivePunch[];
}

export interface TrendPoint {
  date: string;
  required: number;
  present: number;
  absent: number;
  late: number;
  undertimeHours: number;
  overtimeHours: number;
  attendanceRate: number | null;
  /** From verified time logs; otherwise counted from live punches (no lates, absences or hours yet). */
  fromTimeLogs: boolean;
}

export interface LiveTrends {
  clientId: string;
  days: number;
  points: TrendPoint[];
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
