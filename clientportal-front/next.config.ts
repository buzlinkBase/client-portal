import path from "node:path";
import type { NextConfig } from "next";

const isDev = process.env.NODE_ENV !== "production";

// The portal is a BFF: the browser only talks to this app (same origin), never to the API, with one exception: the live hub (a WebSocket that
// only receives "something changed" signals), opened with a short-lived ticket. Its address is PORTAL_HUB_URL, read when the app is built.
const hubOrigins = (() => {
  try {
    const url = new URL(process.env.PORTAL_HUB_URL ?? "");
    const wsScheme = url.protocol === "https:" ? "wss:" : "ws:";
    return ` ${url.origin} ${wsScheme}//${url.host}`;
  } catch {
    return "";
  }
})();

const csp = [
  "default-src 'self'",
  `script-src 'self' 'unsafe-inline'${isDev ? " 'unsafe-eval'" : ""}`,
  "style-src 'self' 'unsafe-inline'",
  "img-src 'self' data:",
  "font-src 'self' data:",
  `connect-src 'self'${hubOrigins}`,
  "frame-ancestors 'none'",
  "base-uri 'self'",
  "form-action 'self'",
  "object-src 'none'",
].join("; ");

const config: NextConfig = {
  output: "standalone",
  turbopack: { root: path.resolve(import.meta.dirname) },
  // The packages every client app shares ship TypeScript source.
  transpilePackages: ["@onepunch/client-core", "@onepunch/client-ui"],
  poweredByHeader: false,
  reactStrictMode: true,
  async headers() {
    return [
      {
        source: "/:path*",
        headers: [
          { key: "Content-Security-Policy", value: csp },
          { key: "X-Frame-Options", value: "DENY" },
          { key: "X-Content-Type-Options", value: "nosniff" },
          { key: "Referrer-Policy", value: "no-referrer" },
          { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=()" },
          { key: "Cache-Control", value: "no-store" },
        ],
      },
    ];
  },
};

export default config;
