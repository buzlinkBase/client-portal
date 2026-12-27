export interface SessionUser {
  id: string;
  clientId: string;
  email: string;
  fullName: string;
  isClientAdmin: boolean;
  permissions: string[];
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

export interface PortalSite {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
}

export interface DeployedPerson {
  guardId: string;
  employeeNo: string;
  name: string;
  role: "Regular" | "Reliever" | "Augmentation";
  since: string;
}

export interface DeployedPost {
  postId: string;
  code: string;
  name: string;
  position: string;
  people: DeployedPerson[];
}

export interface DeployedPersonnel {
  date: string;
  deployed: number;
  sites: { siteId: string; name: string; posts: DeployedPost[] }[];
}

export type DtrStatus = "Pending" | "Verified" | "SignedOff";
export type StaffingStatus = "Ok" | "Short" | "Over";

export interface DtrAnomaly {
  type: string;
  detail: string | null;
  blocking: boolean;
}

export type ConcernKind = "Dispute" | "Comment";
export type ConcernEvent = "Reply" | "Closed" | "Reopened";

export interface ConcernMessage {
  id: string;
  event: ConcernEvent;
  fromClient: boolean;
  author: string;
  text: string;
  at: string;
}

/** A concern about a guard's day or, with no guard, a whole day of the time logs, with both sides' replies. */
export interface Concern {
  id: string;
  kind: ConcernKind;
  workDate: string;
  guardId: string | null;
  guardName: string;
  shiftName: string;
  siteName: string;
  raisedBy: string;
  fromClient: boolean;
  text: string;
  at: string;
  resolved: boolean;
  /** The client spoke last, so an open one waits for the agency. */
  lastFromClient: boolean;
  /** The day is signed off: read only. */
  locked: boolean;
  messages: ConcernMessage[];
}

/** A day of the time logs to open: everyone's, or one guard's. */
export interface DayTarget {
  day: string;
  person?: string;
}

export interface Punch {
  at: string;
  kind: string;
}

/** A concern as a time log carries it; the thread itself is a {@link Concern}. */
export interface DtrFlag {
  id: string;
  kind: ConcernKind;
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
  /** False for a day the agency has not posted yet (shown only when the agency allows it). It may still change. */
  isFinal: boolean;
}

export interface DtrPage {
  rows: DtrRow[];
  total: number;
  /** Hours and counts are of posted days only; `nonFinalRecords` counts the days shown that are not posted yet. */
  totals: { regular: number; overtime: number; nightDiff: number; holiday: number; records: number; anomalies: number; nonFinalRecords: number };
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
  /** The deployment type the period covers; null for every type. */
  deploymentRole: "Regular" | "Augmentation" | null;
  from: string;
  to: string;
  status: "Verified" | "SignedOff";
  verifiedBy: string;
  verifiedAt: string;
  signedOffBy: string | null;
  signedOffAt: string | null;
  /** The agency requires the client's sign-off before this period can be billed. */
  signOffRequired: boolean;
  /** Billable and exportable now: signed off, or verified where sign-off is not required. */
  released: boolean;
  /** Open disputes on its days: it can't be signed off until they are closed. */
  openDisputes: number;
  openComments: number;
}

export interface PeriodGuardLine {
  guardCode: string;
  guardName: string;
  daysWorked: number;
  daysAbsent: number;
  regularHours: number;
  overtimeHours: number;
  nightDiffHours: number;
  holidayHours: number;
  lateMinutes: number;
  anomalies: number;
}

/** A period's hours per guard, for reading on screen. */
export interface PeriodSummary {
  period: DtrPeriod;
  clientName: string;
  siteName: string | null;
  guards: PeriodGuardLine[];
  totals: { regular: number; overtime: number; nightDiff: number; holiday: number; records: number; anomalies: number };
}

export interface DtrFilters {
  from: string;
  to: string;
  siteId?: string;
  shift?: string;
  guard?: string;
  /** Narrow by row status. */
  status?: DtrStatus;
  /** "true" keeps rows with an open flag. */
  flagged?: "true";
  /** "true" keeps rows the checks flagged. */
  anomalous?: "true";
  /** One guard only. */
  guardId?: string;
  /** Only the rows this verified period holds. */
  periodId?: string;
  page: number;
  pageSize: number;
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

/** A paper of the agency itself (permit, registration, certificate) shared with this client. */
export interface CompanyDocument {
  id: string;
  kind: "BusinessPermit" | "BirRegistration" | "SecRegistration" | "Certificate" | "Insurance" | "Other";
  title: string;
  number: string | null;
  issuedOn: string | null;
  expiresOn: string | null;
  status: "NoExpiry" | "Valid" | "ExpiringSoon" | "Expired";
  daysToExpiry: number | null;
  fileName: string;
}

/** The agency details a client may see. */
export interface CompanyProfile {
  name: string;
  registeredName: string;
  address: string;
  contact: string;
  email: string;
  website: string;
  tin: string;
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
  siteId: string;
  position: string | null;
  armed: boolean;
  /** Who the company deployed for this request, each person once. */
  guards: { employeeId: string; name: string; startDate: string; endDate: string | null }[];
}

export interface ManpowerOptions {
  positions: string[];
}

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
  late: number;
  undertime: number;
  notYetIn: number;
  absent: number;
}

/** One site's whole day: its shifts added up. */
export interface LiveSite {
  siteId: string;
  siteName: string;
  tiles: LiveTiles;
  /** Shifts in progress that are short of people. */
  uncovered: number;
}

export interface LiveMissing {
  guardId: string;
  guardName: string;
  postId: string;
  postName: string;
  siteName: string;
  role: string;
  absent: boolean;
  siteId: string;
  shiftName: string;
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

/** A guard deployed to a post with no shift planned for the day: on a rest day. */
export interface LiveRestDay {
  guardId: string;
  guardName: string;
  postId: string;
  postName: string;
  siteName: string;
  role: string;
}

/** One post location's day; people with none are a "No post location" line per property. */
export interface LivePost {
  key: string;
  siteId: string;
  siteName: string;
  postName: string;
  required: number;
  present: number;
  notYetIn: number;
  absent: number;
  late: number;
  undertime: number;
  guardIds: string[];
}

/** The contracted number (all properties) and how short of it the agency is; the counts by type follow the property shown. */
export interface LiveContract {
  required: number | null;
  short: number | null;
  regular: number;
  reliever: number;
  augmentation: number;
}

export interface LiveToday {
  contract?: LiveContract;
  byPost?: LivePost[];
  clientId: string;
  date: string;
  asOf: string;
  hasPlan: boolean;
  tiles: LiveTiles;
  bySite: LiveSite[];
  bySiteShift: LiveSiteShift[];
  shifts: LiveShift[];
  missing: LiveMissing[];
  restDay: LiveRestDay[];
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

/** What a range of time logs adds up to. `late` and `absent` count day records. */
export interface AnalyticsTotals {
  records: number;
  regularHours: number;
  overtimeHours: number;
  nightDiffHours: number;
  late: number;
  absent: number;
  anomalies: number;
}

export interface AnalyticsGuard {
  guardId: string;
  guardName: string;
  days: number;
  minutes: number;
}

/** How final a range's attendance is: only days the agency has posted are final. */
export interface PostingStatus {
  /** The latest posted day; null when nothing is posted yet. */
  postedThrough: string | null;
  /** Days in the range worked out in HRIS but not posted yet. */
  unpostedRecords: number;
  /** The last day in the range with punches. */
  latestPunch: string | null;
}

/** The analytics headline: the range against the range just before it, of the same length. */
export interface AnalyticsSummary {
  from: string;
  to: string;
  previousFrom: string;
  previousTo: string;
  current: AnalyticsTotals;
  previous: AnalyticsTotals;
}

export interface AnalyticsDay {
  date: string;
  totals: AnalyticsTotals;
}

export interface AnalyticsBreakdown {
  anomalies: { key: string; count: number }[];
  topLate: AnalyticsGuard[];
  topAbsent: AnalyticsGuard[];
}

export interface AnalyticsSite {
  siteId: string;
  siteName: string;
  current: AnalyticsTotals;
  previous: AnalyticsTotals;
}

export interface AnalyticsPost extends AnalyticsSite {
  postId: string;
  postName: string;
}

export interface PostReportRow {
  key: string;
  siteId: string;
  siteName: string;
  postId: string | null;
  postName: string;
  days: { date: string; deployed: number; due: number; reported: number }[];
  people: {
    employeeId: string;
    employeeNo: string;
    name: string;
    days: { date: string; role: "Regular" | "Reliever" | "Augmentation"; shift: string | null; due: boolean; timeIn: string | null; timeOut: string | null }[];
  }[];
}

export interface PostReport {
  from: string;
  to: string;
  dates: string[];
  rows: PostReportRow[];
}

export interface AnalyticsRatingMonth {
  period: string;
  average: number;
  count: number;
}

// ---- agency performance (rates are 0–1, null when there is nothing to divide by) ----

export interface PerformanceCoverage {
  shifts: number;
  required: number;
  filled: number;
  fillRate: number | null;
  shortShifts: number;
  previousFillRate: number | null;
  days: { date: string; required: number; filled: number; shortShifts: number }[];
  sites: { siteId: string; siteName: string; required: number; filled: number; fillRate: number | null; shortShifts: number }[];
  posts?: { postId: string; postName: string; siteName: string; required: number; filled: number }[];
  /** Deployed against the contracted number, per day, for the client as a whole. */
  contract?: { date: string; required: number | null; regular: number; reliever: number; augmentation: number; short: number | null }[];
}

export interface PunctualityWeek {
  weekStart: string;
  worked: number;
  onTime: number;
  onTimeRate: number | null;
  lateMinutes: number;
  absences: number;
}

export interface PerformancePunctuality {
  worked: number;
  onTime: number;
  onTimeRate: number | null;
  previousOnTimeRate: number | null;
  averageLateMinutes: number | null;
  absences: number;
  absenceRate: number | null;
  previousAbsenceRate: number | null;
  undertimeDays: number;
  weeks: PunctualityWeek[];
}

export interface PerformanceResponsiveness {
  requests: number;
  pendingRequests: number;
  hoursToDecision: number | null;
  hoursToSchedule: number | null;
  comments: number;
  openComments: number;
  hoursToResolve: number | null;
  periods: number;
  awaitingSignOff: number;
  daysToVerify: number | null;
  daysToSignOff: number | null;
}

export interface PerformanceCompliance {
  guards: number;
  documents: number;
  valid: number;
  expiringSoon: number;
  expired: number;
  noExpiry: number;
  guardsWithIssues: number;
  findingsPer100: number | null;
  previousFindingsPer100: number | null;
  averageRating: number | null;
  ratings: number;
  previousAverageRating: number | null;
}

// ---- guards ----

export interface GuardSummary {
  guardId: string;
  guardCode: string;
  guardName: string;
  daysWorked: number;
  absences: number;
  lateDays: number;
  lateMinutes: number;
  onTimeRate: number | null;
  regularHours: number;
  overtimeHours: number;
  nightDiffHours: number;
  anomalies: number;
  sites: number;
}

export interface GuardDay {
  date: string;
  siteName: string;
  postName: string;
  shiftName: string;
  timeIn: string | null;
  timeOut: string | null;
  /** Time-in against the shift start: negative early, positive late. */
  arrivalMinutes: number | null;
  lateMinutes: number;
  undertimeMinutes: number;
  regularHours: number;
  overtimeHours: number;
  nightDiffHours: number;
  absent: boolean;
  leaveType: string | null;
  role: string | null;
  anomalies: number;
}

export interface GuardProfile {
  summary: GuardSummary;
  previousOnTimeRate: number | null;
  previousAbsences: number;
  days: GuardDay[];
  weeks: PunctualityWeek[];
  places: { siteId: string; siteName: string; postName: string; days: number; coverDays: number }[];
  documents: { title: string; kind: string; number: string | null; expiresOn: string | null; status: "Valid" | "ExpiringSoon" | "Expired" | "NoExpiry" }[];
  ratings: AnalyticsRatingMonth[];
  /** Days after the last posted one, from the live dashboard: provisional, and kept out of everything above (which is posted days only). */
  notPosted: GuardDay[] | null;
}

export interface NotificationList {
  unread: number;
  items: PortalNotification[];
}

// ---- billing ----

export type BillSettlement = "Unpaid" | "PartiallyPaid" | "Paid" | "Overpaid";
/** "BirCertificate" is not a way of paying: it is how a received 2307 shows among a bill's payments. */
export type PaymentMethod = "Cash" | "Check" | "BankTransfer" | "OnlinePayment" | "BirCertificate" | "Other";

/** A bill issued to the client: what it bills, what is left to pay and how it stands. */
export interface PortalBill {
  id: string;
  siNo: string | null;
  referenceNo: string | null;
  label: string;
  periodFrom: string;
  periodTo: string;
  billDate: string;
  dueDate: string;
  amountDue: number;
  paid: number;
  credits: number;
  debits: number;
  balance: number;
  settlement: BillSettlement;
  daysOverdue: number;
  disputed: boolean;
}

export interface PortalBillLine {
  label: string;
  headcount: number;
  rate: number;
  guards: number;
  base: number;
  gross: number;
  net: number;
}

export interface PortalBillDetail {
  bill: PortalBill;
  base: number;
  agencyFee: number;
  vat: number;
  gross: number;
  withholding: number;
  lines: PortalBillLine[];
  payments: { date: string; method: PaymentMethod; reference: string; applied: number }[];
  memos: { memoNo: string; kind: "Credit" | "Debit"; date: string; amount: number; reason: string }[];
  disputes: PortalDispute[] | null;
}

export type DisputeState = "Open" | "Resolved" | "Withdrawn" | "Declined";

export interface DisputeMessage {
  id: string;
  fromClient: boolean;
  author: string;
  text: string;
  at: string;
}

/** A dispute on a bill with the replies of both sides. */
export interface PortalDispute {
  id: string;
  invoiceId: string;
  raisedOn: string;
  amount: number | null;
  reason: string;
  state: DisputeState;
  resolution: string | null;
  resolvedOn: string | null;
  mine: boolean;
  canReply: boolean;
  messages: DisputeMessage[];
}

export type SignoffStatus = "Pending" | "Approved" | "Rejected" | "Disputed";

/** A name on an issued bill that a client user signs digitally. `mine` is the signed-in user's own; `canDecide` is whether it is their turn. */
export interface PortalBillSignoff {
  id: string;
  invoiceId: string;
  siNo: string | null;
  periodFrom: string;
  periodTo: string;
  amount: number;
  label: string;
  name: string;
  title: string | null;
  status: SignoffStatus;
  decidedAt: string | null;
  decidedBy: string | null;
  reason: string | null;
  mine: boolean;
  canDecide: boolean;
  /** The agency's setting: approving needs the person's own signature. */
  signatureRequired: boolean;
  /** The signature it was approved with, a PNG as base64; null when approved without one. */
  signature: string | null;
}

/** The signed-in person's own signature: a PNG as base64, or null when none is saved. */
export interface MySignature {
  image: string | null;
}

export interface AgingTotals {
  current: number;
  days1To30: number;
  days31To60: number;
  days61To90: number;
  over90: number;
  total: number;
}

export interface BillingSummary {
  balance: number;
  overdue: number;
  openBills: number;
  overdueBills: number;
  owed: AgingTotals;
  /** Payments received that are not yet applied to a bill. */
  credits: number;
  nextDue: string | null;
}

export interface PortalPayment {
  id: string;
  date: string;
  method: PaymentMethod;
  referenceNo: string | null;
  receiptNo: string | null;
  amount: number;
  /** The SI/BS numbers of the bills it settled. */
  bills: string[];
}

/** A file the agency shared on a payment: the official receipt, the deposit slip. */
export interface PortalPaymentFile {
  id: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  /** The client uploaded it (its 2307), as opposed to the agency. */
  byClient: boolean;
  /** The signed-in user uploaded it and the agency has not yet marked the certificate received. */
  canRemove: boolean;
}

/** A payment as the agency recorded it. The agency's own notes and the files it hid are not here. */
export interface PortalPaymentDetail {
  id: string;
  date: string;
  method: PaymentMethod;
  referenceNo: string | null;
  bank: string | null;
  receiptNo: string | null;
  amount: number;
  /** The tax the client withheld, covered by its BIR 2307 certificate. */
  withholding: number;
  certificateReceivedOn: string | null;
  bills: { siNo: string; amount: number }[];
  files: PortalPaymentFile[];
  /** Tax was withheld and the agency has not yet marked the certificate received: the client may add its 2307. */
  canUploadCertificate: boolean;
}

/** Something the client told the agency it paid. Accounting records the payment or turns the notice down. */
export interface PaymentProof {
  id: string;
  siNo: string | null;
  amount: number;
  paidOn: string;
  referenceNo: string | null;
  notes: string | null;
  sentBy: string | null;
  sentAt: string;
  state: "Waiting" | "Accepted" | "Rejected";
  /** Why it was turned down, or the number of the receipt made from it. */
  decision: string | null;
  file: { id: string; fileName: string; contentType: string } | null;
}

export interface PaymentProofs {
  /** The agency receives proofs of payment through the portal. */
  canSend: boolean;
  proofs: PaymentProof[];
}

export type StatementEntryKind = "Bill" | "DebitMemo" | "Payment" | "CreditMemo";

export interface StatementView {
  from: string;
  to: string;
  opening: number;
  closing: number;
  charges: number;
  payments: number;
  lines: { entry: { date: string; kind: StatementEntryKind; reference: string; description: string; charge: number; credit: number }; balance: number }[];
  openBills: { invoiceId: string; siNo: string | null; label: string; billDate: string; dueDate: string; daysOverdue: number; balance: number; disputed: boolean }[];
  owed: AgingTotals;
  credits: number;
}

// ---- time log grid ----

export interface DtrGridCell {
  hours: number;
  /** AB absent, LV leave, for a day not worked. */
  code: string | null;
  dayType: string;
  openDisputes: number;
  openComments: number;
}

export interface DtrGridRow {
  guardId: string;
  guardCode: string;
  guardName: string;
  shift: "Day" | "Night";
  days: (DtrGridCell | null)[];
  totalHours: number;
  daysWorked: number;
}

export interface DtrGrid {
  dates: string[];
  rows: DtrGridRow[];
  dayTotals: number[];
  /** Per date, the open concerns about the whole day (or a guard with no row for it). */
  dayConcerns: { openDisputes: number; openComments: number }[];
}


export interface PostingShift {
  id: string;
  shiftLabel: string;
  startTime: string | null;
  endTime: string | null;
  headcount: number;
  daysOfWeek: string[];
  effectiveFrom: string;
  effectiveTo: string | null;
}

export interface PostingPost {
  id: string;
  code: string;
  name: string;
  position: string;
  armed: boolean;
  notes: string | null;
  shifts: PostingShift[];
}

export interface PostingProperty {
  id: string;
  code: string;
  name: string;
  /** Retired in Client Admin: listed only while post locations are still on it, and takes no new ones. */
  retired: boolean;
  posts: PostingPost[];
}

export interface PostingPerson {
  deploymentId: string;
  employeeNo: string;
  name: string;
  role: "Regular" | "Reliever" | "Augmentation";
  startDate: string;
  endDate: string | null;
  propertyId: string | null;
  postId: string | null;
}

export interface Posting {
  properties: PostingProperty[];
  people: PostingPerson[];
}

export interface ScheduleDay {
  date: string;
  /** Today or later, with the guard on one of your properties. */
  open: boolean;
  /** Null: the guard's regular schedule. */
  shiftName: string | null;
  fromDeployment: boolean;
  /** A change waiting for the company; a null shift asks for the day to be cleared. */
  pending: { requestId: string; shiftName: string | null; mine: boolean } | null;
}

export interface SchedulePerson {
  employeeId: string;
  employeeNo: string;
  name: string;
  propertyId: string | null;
  days: ScheduleDay[];
}

export interface ScheduleGrid {
  today: string;
  noProperties: boolean;
  properties: { id: string; name: string }[];
  shifts: { id: string; name: string; startTime: string; endTime: string }[];
  people: SchedulePerson[];
}

export interface ScheduleCell {
  employeeId: string;
  payrollDate: string;
  timeShiftId: string | null;
}

export interface SubmittedSchedule {
  requestId: string;
  days: number;
  replaced: number;
}

/** A request still waiting, with the days it holds; a null shift asks for the day to be cleared. */
export interface ScheduleRequestDetail {
  id: string;
  note: string | null;
  cells: (ScheduleCell & { name: string; shiftName: string | null })[];
}

export interface ScheduleRequest {
  /** The company's comment on a declined request. */
  decisionNote: string | null;
  id: string;
  status: "ForApproval" | "Approved" | "Declined" | "Withdrawn";
  note: string | null;
  createdAt: string;
  decidedAtUtc: string | null;
  days: number;
  people: number;
  fromDate: string | null;
  toDate: string | null;
}
