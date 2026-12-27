import type { SessionUser } from "./types";

/** Mirror of the API's permission keys that the UI gates on. The API enforces them; this only decides what to show. */
export const P = {
  timeLogsView: "timelogs:view",
  timeLogsReview: "timelogs:review",
  timeLogsSignoff: "timelogs:signoff",
  timeLogsExport: "timelogs:export",
  vaultView: "vault:view",
  noticesView: "notices:view",
  ratingsSubmit: "ratings:submit",
  postingManage: "posting:manage",
  scheduleManage: "schedule:manage",
  manpowerRequest: "manpower:request",
  invoicesView: "invoices:view",
  invoicesDownload: "invoices:download",
  paymentsView: "payments:view",
} as const;

/** No admin shortcut: the API already hands admins every permission of the sections the agency switched on, and nothing beyond them. */
export const can = (user: SessionUser, permission: string) => user.permissions.includes(permission);
