import "server-only";
import { env } from "./env";

/** An API call that failed: the HTTP status and a message safe to show the user. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

interface Envelope {
  message?: string;
  status?: number;
  data?: unknown;
}

function isEnvelope(value: unknown): value is Envelope {
  return typeof value === "object" && value !== null && "status" in value && "message" in value;
}

export interface CallOptions {
  method?: string;
  token?: string;
  json?: unknown;
  /** Raw JSON text to forward as-is (the BFF proxy). */
  rawBody?: string;
  forwardedFor?: string | null;
}

export interface ApiResult<T = unknown> {
  status: number;
  data: T;
}

/** One call to the portal API with the {message,status,data} envelope removed and failures turned into ApiError. */
export async function callApi<T = unknown>(path: string, options: CallOptions = {}): Promise<ApiResult<T>> {
  const url = `${env().portalApiUrl.replace(/\/+$/, "")}/api/v1/${path.replace(/^\/+/, "")}`;
  const headers: Record<string, string> = { Accept: "application/json" };
  if (options.token) headers.Authorization = `Bearer ${options.token}`;
  if (options.forwardedFor) headers["X-Forwarded-For"] = options.forwardedFor;

  let body: string | undefined;
  if (options.rawBody) body = options.rawBody;
  else if (options.json !== undefined) body = JSON.stringify(options.json);
  if (body !== undefined) headers["Content-Type"] = "application/json";

  let response: Response;
  try {
    response = await fetch(url, {
      method: options.method ?? "GET",
      headers,
      body,
      cache: "no-store",
      signal: AbortSignal.timeout(20_000),
    });
  } catch {
    throw new ApiError(502, "Can't reach the portal service. Try again in a moment.");
  }

  const text = await response.text();
  let parsed: unknown;
  try {
    parsed = text ? JSON.parse(text) : undefined;
  } catch {
    parsed = undefined;
  }

  if (!response.ok) {
    if (response.status >= 500) {
      console.error(`Portal API ${response.status} for ${options.method ?? "GET"} ${url}`, text.slice(0, 2000));
      throw new ApiError(response.status, "The portal service had a problem. Try again in a moment.");
    }
    const message = isEnvelope(parsed) && parsed.message ? parsed.message : "The request failed.";
    throw new ApiError(response.status, message);
  }
  return { status: response.status, data: (isEnvelope(parsed) ? parsed.data : parsed) as T };
}
