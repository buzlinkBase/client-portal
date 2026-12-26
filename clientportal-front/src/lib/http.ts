import { HttpError, request } from "@onepunch/client-core/browser/shell-client";

// Browser-side calls to the portal's own server, which holds the tokens. A session that ended, or a client switched in another tab, is
// handled by `request`.
export { HttpError, request };

interface Init {
  method?: string;
  json?: unknown;
}

/** Sends a multipart form (a file upload) to one of this app's own upload routes. */
export const upload = <T>(url: string, form: FormData) => request<T>(url, { form });

export const bff = <T>(path: string, init?: Init) => request<T>(`/api/bff/${path}`, init);
export const auth = <T>(path: string, init?: Init) => request<T>(`/api/auth/${path}`, init);
