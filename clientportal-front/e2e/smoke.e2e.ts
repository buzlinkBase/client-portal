import { createCipheriv, randomBytes } from "node:crypto";
import { expect, test, type BrowserContext } from "@playwright/test";

/** The session Client Admin would have left after signing in: a JWE (dir, A256GCM) under the shared secret. */
function sessionCookie(): string {
  const later = Date.now() + 3_600_000;
  const session = {
    accessToken: "a", refreshToken: "r", accessExpiresAt: later, refreshExpiresAt: later,
    account: { id: "account", email: "ana@client.test", name: "Ana Cruz" },
  };
  const header = Buffer.from(JSON.stringify({ alg: "dir", enc: "A256GCM" })).toString("base64url");
  const iv = randomBytes(12);
  const cipher = createCipheriv("aes-256-gcm", Buffer.alloc(32, 1), iv).setAAD(Buffer.from(header));
  const text = Buffer.concat([cipher.update(JSON.stringify({ session, exp: Math.floor(later / 1000) })), cipher.final()]);
  return [header, "", iv.toString("base64url"), text.toString("base64url"), cipher.getAuthTag().toString("base64url")].join(".");
}

const signIn = (context: BrowserContext, client?: string) =>
  context.addCookies(
    [{ name: "cs_session", value: sessionCookie() }, ...(client ? [{ name: "cs_client", value: client }] : [])].map((c) => ({ ...c, domain: "localhost", path: "/" })),
  );

/** Where the server sends a request, without following it (Client Admin isn't running here). */
const redirectOf = async (context: BrowserContext, path: string) => (await context.request.get(path, { maxRedirects: 0 })).headers()["location"];

test("someone signed out goes to Client Admin and comes back to the page they wanted", async ({ context }) => {
  expect(await redirectOf(context, "/billing?tab=open")).toBe(
    "http://localhost:3400/login?returnUrl=http%3A%2F%2Flocalhost%3A3310%2Fbilling%3Ftab%3Dopen",
  );
});

test("links from before the move keep their tokens", async ({ context }) => {
  expect(await redirectOf(context, "/accept-invite?token=abc")).toBe("http://localhost:3400/accept-invite?token=abc");
  expect(await redirectOf(context, "/users")).toBe("http://localhost:3400/users");
});

test("the first screen renders in the shared frame and fits the window", async ({ page, context }, testInfo) => {
  await signIn(context);
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));

  await page.goto("/");
  await expect(page.getByRole("heading", { name: "Welcome, Ana Cruz" })).toBeVisible();
  await expect(page.locator("[data-shell-client]")).toHaveCount(1);
  await page.waitForLoadState("networkidle");
  await page.screenshot({ path: testInfo.outputPath("screen.png"), fullPage: true });

  const width = await page.evaluate(() => document.documentElement.scrollWidth);
  expect.soft(width, "page scrolls sideways").toBeLessThanOrEqual(page.viewportSize()!.width);
  expect(errors, "uncaught errors").toEqual([]);
});

test("a client without the portal is sent to Client Admin", async ({ context }) => {
  await signIn(context, "11111111-1111-4111-8111-000000000002");
  expect(await redirectOf(context, "/")).toBe("http://localhost:3400/");
});
