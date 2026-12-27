"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bff, upload } from "./http";
import type {
  BillingSummary,
  DtrGrid,
  PortalBill,
  PortalBillDetail,
  PortalBillSignoff,
  MySignature,
  DisputeMessage,
  PaymentProof,
  PaymentProofs,
  PortalPayment,
  PortalPaymentDetail,
  PortalPaymentFile,
  StatementView,
  CompanyDocument,
  CompanyProfile,
  GuardDocument,
  GuardRow,
  ManpowerOptions,
  ManpowerRequest,
  MyRating,
  NotificationList,
  Notice,
  DtrFilters,
  Concern,
  ConcernKind,
  Punch,
  DtrPage,
  DtrPeriod,
  PeriodSummary,
  HeadcountRow,
  LiveToday,
  LiveTrends,
  AnalyticsBreakdown,
  AnalyticsDay,
  AnalyticsPost,
  PostReport,
  AnalyticsRatingMonth,
  AnalyticsSite,
  AnalyticsSummary,
  GuardProfile,
  GuardSummary,
  PerformanceCompliance,
  PerformanceCoverage,
  PerformancePunctuality,
  PerformanceResponsiveness,
  PortalSite,
  DeployedPersonnel,
  PostingStatus,
} from "./types";

const keys = {
  sites: ["sites"] as const,
};

export const usePersonnel = (siteId?: string) =>
  useQuery({
    queryKey: ["personnel", siteId],
    queryFn: () => bff<DeployedPersonnel>(`sites/personnel${toQuery({ siteId })}`),
    placeholderData: (previous) => previous,
  });

export const usePostReport = (from: string, to: string, siteId: string | undefined) =>
  useQuery({
    queryKey: ["post-report", from, to, siteId],
    queryFn: () => bff<PostReport>(`sites/post-report${toQuery({ from, to, siteId })}`),
    placeholderData: (previous) => previous,
  });

export const useSites = () => useQuery({ queryKey: keys.sites, queryFn: () => bff<PortalSite[]>("sites") });

/** A mutation that refreshes the given cached lists when it succeeds. */
function useAction<TArgs, TResult = unknown>(run: (args: TArgs) => Promise<TResult>, invalidate: readonly (readonly string[])[]) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: run,
    onSuccess: () => Promise.all(invalidate.map((queryKey) => client.invalidateQueries({ queryKey }))),
  });
}

/** Builds `?a=1&b=2` from the defined values only. */
export function toQuery(params: Record<string, string | number | undefined>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== "") search.set(key, String(value));
  }
  const text = search.toString();
  return text ? `?${text}` : "";
}

export const useDtr = (filters: DtrFilters) =>
  useQuery({
    queryKey: ["dtr", filters],
    queryFn: () => bff<DtrPage>(`dtr${toQuery({ ...filters })}`),
    placeholderData: (previous) => previous,
  });

export const useHeadcount = (filters: Pick<DtrFilters, "from" | "to" | "siteId">) =>
  useQuery({ queryKey: ["headcount", filters], queryFn: () => bff<HeadcountRow[]>(`dtr/headcount${toQuery({ ...filters })}`) });

export type AnalyticsFilters = Pick<DtrFilters, "from" | "to" | "siteId">;

/** One analytics section. Each is its own call, made only when its section is mounted (see LazySection). */
function useAnalyticsSection<T>(section: string, filters: AnalyticsFilters) {
  return useQuery({
    queryKey: ["analytics", section, filters],
    queryFn: () => bff<T>(`analytics/${section}${toQuery({ ...filters })}`),
    placeholderData: (previous) => previous,
  });
}

export const useAnalyticsSummary = (filters: AnalyticsFilters) => useAnalyticsSection<AnalyticsSummary>("summary", filters);
export const useAnalyticsDays = (filters: AnalyticsFilters) => useAnalyticsSection<AnalyticsDay[]>("days", filters);
export const useAnalyticsBreakdown = (filters: AnalyticsFilters) => useAnalyticsSection<AnalyticsBreakdown>("breakdown", filters);
export const useAnalyticsSites = (filters: AnalyticsFilters) => useAnalyticsSection<AnalyticsSite[]>("sites", filters);
export const useAnalyticsPosts = (filters: AnalyticsFilters) => useAnalyticsSection<AnalyticsPost[]>("posts", filters);
export const useAnalyticsRatings = (filters: AnalyticsFilters) => useAnalyticsSection<AnalyticsRatingMonth[]>("ratings", filters);

export const useCoverage = (filters: AnalyticsFilters) => useAnalyticsSection<PerformanceCoverage>("performance/coverage", filters);
export const usePunctuality = (filters: AnalyticsFilters) => useAnalyticsSection<PerformancePunctuality>("performance/punctuality", filters);
export const useResponsiveness = (filters: AnalyticsFilters) => useAnalyticsSection<PerformanceResponsiveness>("performance/responsiveness", filters);
export const useCompliance = (filters: AnalyticsFilters) => useAnalyticsSection<PerformanceCompliance>("performance/compliance", filters);

export const useGuardSummaries = (filters: AnalyticsFilters) => useAnalyticsSection<GuardSummary[]>("guards", filters);
export const useGuardProfile = (guardId: string, filters: AnalyticsFilters) => useAnalyticsSection<GuardProfile>(`guards/${guardId}`, filters);

/** How far the time logs are final (posted) for a range. */
export const usePosting = (range: { from: string; to: string }) =>
  useQuery({ queryKey: ["dtr-posting", range], queryFn: () => bff<PostingStatus>(`dtr/posting${toQuery({ ...range })}`), staleTime: 5 * 60_000 });

export const usePeriods = () => useQuery({ queryKey: ["dtr-periods"], queryFn: () => bff<DtrPeriod[]>("dtr-periods") });

/** A period's hours per guard; asked for only while one is open. */
export const usePeriodSummary = (id: string | null) =>
  useQuery({ queryKey: ["dtr-period-summary", id], queryFn: () => bff<PeriodSummary>(`dtr-periods/${id}/summary`), enabled: !!id });

export const useSignOff = () => useAction((id: string) => bff<DtrPeriod>(`dtr-periods/${id}/sign-off`, { method: "POST" }), [["dtr-periods"], ["dtr"], ["dtr-period-summary"]]);

export interface ConcernFilters {
  from?: string;
  to?: string;
  guardId?: string;
  periodId?: string;
}

/** Concerns about days of the time logs. Asked for afresh whenever they are opened: the agency may have answered. */
export const useConcerns = (filters: ConcernFilters) =>
  useQuery({ queryKey: ["concerns", filters], queryFn: () => bff<Concern[]>(`dtr/concerns${toQuery({ ...filters })}`), staleTime: 0 });

/** The grid marks concerns, the rows carry them and the periods count them. */
const CONCERN_KEYS = [["concerns"], ["dtr"], ["dtr-periods"]] as const;

export const useRaiseConcern = () =>
  useAction(
    (v: { date: string; guardId?: string; periodId?: string; kind: ConcernKind; text: string }) => bff<Concern>("dtr/concerns", { method: "POST", json: v }),
    CONCERN_KEYS,
  );

export const useConcernAction = () =>
  useAction(
    (v: { id: string; action: "reply" | "close" | "reopen"; text: string }) =>
      bff<Concern>(`dtr/concerns/${v.id}/${v.action}`, { method: "POST", json: { text: v.text } }),
    CONCERN_KEYS,
  );

/** The punches behind one posted time log. */
export const usePunches = (recordId: string | undefined) =>
  useQuery({ queryKey: ["dtr-punches", recordId], queryFn: () => bff<Punch[]>(`dtr/${recordId}/punches`), enabled: !!recordId });

export const useGuardRows = () => useQuery({ queryKey: ["vault-guards"], queryFn: () => bff<GuardRow[]>("vault/guards") });

export const useGuardDocuments = (guardId: string | null) =>
  useQuery({ queryKey: ["vault-documents", guardId], queryFn: () => bff<GuardDocument[]>(`vault/documents${toQuery({ guardId: guardId ?? undefined })}`), enabled: !!guardId });

export const useCompanyProfile = () => useQuery({ queryKey: ["company-profile"], queryFn: () => bff<CompanyProfile>("vault/company/profile") });

export const useCompanyDocuments = () => useQuery({ queryKey: ["company-documents"], queryFn: () => bff<CompanyDocument[]>("vault/company/documents") });

export const useNotices = () => useQuery({ queryKey: ["notices"], queryFn: () => bff<Notice[]>("notices") });

export const useMyRatings = () => useQuery({ queryKey: ["my-ratings"], queryFn: () => bff<MyRating[]>("ratings/mine") });

export const useSubmitRating = () =>
  useAction(
    (v: { siteId: string | null; guardId: string | null; stars: number; comment: string | null }) => bff<MyRating>("ratings", { method: "POST", json: v }),
    [["my-ratings"]],
  );

export const useManpower = () => useQuery({ queryKey: ["manpower"], queryFn: () => bff<ManpowerRequest[]>("manpower") });

/** The types of guard the request form suggests. */
export const useManpowerOptions = (enabled: boolean) =>
  useQuery({ queryKey: ["manpower-options"], queryFn: () => bff<ManpowerOptions>("manpower/options"), enabled });

export interface ManpowerBody {
  kind: string;
  fromDate: string;
  toDate: string;
  startTime: string | null;
  endTime: string | null;
  guardsNeeded: number;
  permanent: boolean;
  reason: string;
  details: string | null;
  position: string | null;
  armed: boolean;
}

/** A new request, or with an id the change of one still waiting. */
export const useSaveManpower = () =>
  useAction(
    ({ id, ...body }: ManpowerBody & { id?: string }) =>
      bff<ManpowerRequest>(id ? `manpower/${id}` : "manpower", { method: id ? "PUT" : "POST", json: body }),
    [["manpower"]],
  );

export const useCancelManpower = () => useAction((id: string) => bff<ManpowerRequest>(`manpower/${id}/cancel`, { method: "POST" }), [["manpower"]]);

// ---- live attendance ----

export const LIVE_KEY = ["live"] as const;

/**
 * Today's attendance. The live line refreshes it the moment punches arrive; the minute poll keeps shift phases (not yet in, absent)
 * moving when nothing is punched, and is the fallback when live updates are off.
 */
export const useLiveToday = (siteId: string | undefined, date?: string) =>
  useQuery({
    queryKey: [...LIVE_KEY, "today", siteId, date],
    queryFn: () => bff<LiveToday>(`live/today${toQuery({ siteId, date })}`),
    placeholderData: (previous) => previous,
  });

export const useLiveTrends = (days: number, siteId: string | undefined) =>
  useQuery({
    queryKey: [...LIVE_KEY, "trends", days, siteId],
    queryFn: () => bff<LiveTrends>(`live/trends${toQuery({ days, siteId })}`),
    placeholderData: (previous) => previous,
  });

// ---- the bell ----

export const NOTIFICATIONS_KEY = ["notifications"] as const;

/** The bell's list. The live line refreshes it the moment something is added; the slow poll is only the fallback when live updates are off. */
export const useNotifications = () =>
  useQuery({
    queryKey: NOTIFICATIONS_KEY,
    queryFn: () => bff<NotificationList>("notifications?take=20"),
  });

/** The notification page's list: the newest 100, the most the server returns. It shares the bell's key prefix so reads and live pushes refresh it. */
export const useNotificationHistory = () =>
  useQuery({
    queryKey: [...NOTIFICATIONS_KEY, "history"] as const,
    queryFn: () => bff<NotificationList>("notifications?take=100"),
  });

/** Marks the given notifications (or all of them, with no ids) as read. */
export const useMarkNotificationsRead = () => useAction((ids: string[] | null) => bff("notifications/read", { method: "POST", json: { ids } }), [NOTIFICATIONS_KEY]);

// ---- billing ----

export const BILLING_KEY = ["billing"] as const;

export const useBillingSummary = () => useQuery({ queryKey: [...BILLING_KEY, "summary"], queryFn: () => bff<BillingSummary>("billing/summary") });

export const useBills = () => useQuery({ queryKey: [...BILLING_KEY, "bills"], queryFn: () => bff<PortalBill[]>("billing/bills") });

export const useBill = (id: string | null) =>
  useQuery({ queryKey: [...BILLING_KEY, "bill", id], queryFn: () => bff<PortalBillDetail>(`billing/bills/${id}`), enabled: !!id });

/** The bills waiting for the signed-in user's digital signature. */
export const useMySignoffs = () => useQuery({ queryKey: [...BILLING_KEY, "signoffs"], queryFn: () => bff<PortalBillSignoff[]>("billing/signoffs") });

/** Every signature one bill asks for, and where each stands. */
export const useBillSignoffs = (id: string | null) =>
  useQuery({ queryKey: [...BILLING_KEY, "bill-signoffs", id], queryFn: () => bff<PortalBillSignoff[]>(`billing/bills/${id}/signoffs`), enabled: !!id });

const MY_SIGNATURE_KEY = ["my-signature"] as const;

export const useMySignature = () => useQuery({ queryKey: MY_SIGNATURE_KEY, queryFn: () => bff<MySignature>("billing/my-signature") });

export function useSaveMySignature() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (image: string) => bff<MySignature>("billing/my-signature", { method: "PUT", json: { image } }),
    onSuccess: (saved) => client.setQueryData(MY_SIGNATURE_KEY, saved),
  });
}

/** Approves the user's own signature on a bill, or disputes it: the reason, and the amount in question when it names one. */
export const useDecideSignoff = () =>
  useAction(
    (v: { id: string; approve: boolean; reason?: string; amount?: number | null }) =>
      bff<PortalBillSignoff>(`billing/signoffs/${v.id}/${v.approve ? "approve" : "reject"}`, {
        method: "POST",
        json: v.approve ? undefined : { reason: v.reason ?? "", amount: v.amount ?? null },
      }),
    [BILLING_KEY],
  );

/** The client answers in one of its disputes. */
export const useReplyDispute = () =>
  useAction((v: { id: string; text: string }) => bff<DisputeMessage>(`billing/disputes/${v.id}/reply`, { method: "POST", json: { text: v.text } }), [BILLING_KEY]);

/** The client takes a dispute back; the approval it held is open again. */
export const useWithdrawDispute = () =>
  useAction((id: string) => bff<void>(`billing/disputes/${id}/withdraw`, { method: "POST" }), [BILLING_KEY]);

export const usePortalPayments = (enabled: boolean) =>
  useQuery({ queryKey: [...BILLING_KEY, "payments"], queryFn: () => bff<PortalPayment[]>("billing/payments"), enabled });

export const usePortalPayment = (id: string | null) =>
  useQuery({ queryKey: [...BILLING_KEY, "payment", id], queryFn: () => bff<PortalPaymentDetail>(`billing/payments/${id}`), enabled: !!id });

/** The client adds its BIR 2307 to a payment it withheld tax on. */
export const useUploadCertificate = () =>
  useAction(
    (v: { id: string; file: File }) => {
      const form = new FormData();
      form.append("file", v.file);
      return upload<PortalPaymentFile>(`/api/upload/billing-certificate/${v.id}`, form);
    },
    [BILLING_KEY],
  );

/** The client takes back a certificate it uploaded. */
export const useRemoveCertificate = () =>
  useAction((v: { id: string; fileId: string }) => bff<void>(`billing/payments/${v.id}/files/${v.fileId}`, { method: "DELETE" }), [BILLING_KEY]);

export const usePaymentProofs = () => useQuery({ queryKey: [...BILLING_KEY, "payment-proofs"], queryFn: () => bff<PaymentProofs>("billing/payment-proofs") });

/** The client tells the agency it paid, with the deposit slip or transfer receipt. */
export const useSendPaymentProof = () =>
  useAction(
    (v: { invoiceId?: string; amount: number; paidOn: string; referenceNo?: string; notes?: string; file?: File | null }) => {
      const form = new FormData();
      if (v.invoiceId) form.append("invoiceId", v.invoiceId);
      form.append("amount", v.amount.toFixed(2));
      form.append("paidOn", v.paidOn);
      if (v.referenceNo) form.append("referenceNo", v.referenceNo);
      if (v.notes) form.append("notes", v.notes);
      if (v.file) form.append("file", v.file);
      return upload<PaymentProof>("/api/upload/payment-proof", form);
    },
    [BILLING_KEY],
  );

export const useStatement = (range: { from: string; to: string }) =>
  useQuery({ queryKey: [...BILLING_KEY, "statement", range], queryFn: () => bff<StatementView>(`billing/statement${toQuery(range)}`) });

// ---- time log grid ----

export const useDtrGrid = (filters: { from: string; to: string; siteId?: string; guard?: string; periodId?: string }, enabled: boolean) =>
  useQuery({ queryKey: ["dtr", "grid", filters], queryFn: () => bff<DtrGrid>(`dtr/grid${toQuery(filters)}`), enabled });

