import type { SessionUser } from "./types";

/** Mirror of the API's permission keys that the UI gates on. The API enforces them; this only decides what to show. */
export const P = {
  usersView: "users:view",
  usersInvite: "users:invite",
  usersAssignRoles: "users:assign-roles",
  usersManage: "users:manage",
  rolesManage: "roles:manage",
  timeLogsView: "timelogs:view",
  timeLogsReview: "timelogs:review",
  timeLogsSignoff: "timelogs:signoff",
  timeLogsExport: "timelogs:export",
  invoicesView: "invoices:view",
  invoicesDownload: "invoices:download",
  paymentsView: "payments:view",
  paymentsSubmitProof: "payments:submitproof",
  vaultView: "vault:view",
  noticesView: "notices:view",
  ratingsSubmit: "ratings:submit",
  manpowerRequest: "manpower:request",
  disputesView: "disputes:view",
  disputesCreate: "disputes:create",
} as const;

export const can = (user: SessionUser, permission: string) => user.isClientAdmin || user.permissions.includes(permission);
