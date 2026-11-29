import "server-only";
import { createHash, createHmac, randomUUID } from "node:crypto";

// HMAC signing of this server's calls to the API (format v1). The receiving side is RequestSignature in
// tenantstore's Onepunch.Common.Lib; the two must produce the same canonical string.

// Headers that decide whom a call acts for, in this order; empty when absent.
const SIGNED_HEADERS = ["x-tenant-id", "x-acting-user-id", "x-portal-client-ip", "x-client-id"];

export interface SignatureParts {
  key: string;
  method: string;
  url: string;
  headers: Record<string, string>;
  timestamp: string;
  nonce: string;
  bodyHash: string;
}

export function hashBody(body: string | ArrayBuffer | undefined): string {
  const bytes = typeof body === "string" ? Buffer.from(body, "utf8") : Buffer.from(body ?? new ArrayBuffer(0));
  return createHash("sha256").update(bytes).digest("hex");
}

export function signature({ key, method, url, headers, timestamp, nonce, bodyHash }: SignatureParts): string {
  const { pathname, search } = new URL(url);
  const target = `${pathname}${search}`;
  // From the first /api/v on, so a gateway prefix doesn't matter.
  const start = target.toLowerCase().indexOf("/api/v");
  const byName = new Map(Object.entries(headers).map(([name, value]) => [name.toLowerCase(), value]));
  const canonical = [
    "v1",
    method.toUpperCase(),
    start < 0 ? target : target.slice(start),
    timestamp,
    nonce,
    bodyHash,
    ...SIGNED_HEADERS.map((name) => byName.get(name) ?? ""),
  ].join("\n");
  return `v1=${createHmac("sha256", key).update(canonical, "utf8").digest("hex")}`;
}

/** The request's headers plus its signature; unchanged while no key is configured. */
export function signedHeaders(
  key: string | undefined,
  method: string,
  url: string,
  headers: Record<string, string> = {},
  body?: string | ArrayBuffer,
): Record<string, string> {
  if (!key) return headers;
  const timestamp = Math.floor(Date.now() / 1000).toString();
  const nonce = randomUUID();
  const bodyHash = hashBody(body);
  return {
    ...headers,
    "X-Signature-Timestamp": timestamp,
    "X-Signature-Nonce": nonce,
    "X-Content-SHA256": bodyHash,
    "X-Signature": signature({ key, method, url, headers, timestamp, nonce, bodyHash }),
  };
}
