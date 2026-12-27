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

test("a scheduler takes a day out of a waiting request and reads why another was declined", async ({ page, context }, testInfo) => {
  await signIn(context);
  await page.goto("/schedule?tab=requests");
  await expect(page.getByText("No relief that week")).toBeVisible();
  await page.getByRole("button", { name: "Edit" }).click();
  await expect(page.getByText(/^Editing your request of/)).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath("editing.png"), fullPage: true });
  await page.locator(".ant-tag", { hasText: "Barulo, Romnick" }).first().locator(".ant-tag-close-icon").click();
  await page.getByRole("button", { name: "Save changes" }).click();
  const saved = page.waitForRequest((request) => request.method() === "PUT" && request.url().endsWith("/api/bff/schedule/requests/r1"));
  await page.getByRole("dialog").getByRole("button", { name: "Save" }).click();
  expect((await saved).postDataJSON().cells).toHaveLength(1);
  await expect(page.getByText("Request updated.")).toBeVisible();
});

test("a client edits a waiting manpower request and sees who was deployed for an approved one", async ({ page, context }, testInfo) => {
  await signIn(context);
  await page.goto("/manpower");
  await expect(page.getByText("1 of 2 deployed")).toBeVisible();
  await page.getByRole("button", { name: "Edit" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByRole("spinbutton", { name: "How many guards?" }).fill("4");
  await page.screenshot({ path: testInfo.outputPath("manpower-edit.png"), fullPage: true });
  const saved = page.waitForRequest((request) => request.method() === "PUT" && request.url().endsWith("/api/bff/manpower/m1"));
  await dialog.getByRole("button", { name: "Save changes" }).click();
  expect((await saved).postDataJSON()).toMatchObject({ guardsNeeded: 4, reason: "Town fiesta" });
  await expect(page.getByText("Request updated.")).toBeVisible();
});

test("a scheduler picks a day, sets a shift and sends it for approval", async ({ page, context }, testInfo) => {
  await signIn(context);
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));

  await page.goto("/schedule");
  await page.getByRole("button", { name: /^Barulo, Romnick, / }).first().click();
  await page.getByRole("combobox", { name: "Set the selected days to" }).click();
  await page.getByTitle(/^Day shift/).click();
  await page.getByRole("button", { name: "Send 1 for approval" }).click();
  await page.screenshot({ path: testInfo.outputPath("schedule.png"), fullPage: true });
  const sent = page.waitForRequest((request) => request.method() === "POST" && request.url().endsWith("/api/bff/schedule/requests"));
  await page.getByRole("dialog").getByRole("button", { name: "Send" }).click();
  expect((await sent).postDataJSON().cells).toHaveLength(1);
  await expect(page.getByText("Sent for approval.")).toBeVisible();

  await page.screenshot({ path: testInfo.outputPath("schedule-after.png"), fullPage: true });
  const width = await page.evaluate(() => document.documentElement.scrollWidth);
  expect.soft(width, "page scrolls sideways").toBeLessThanOrEqual(page.viewportSize()!.width);
  expect(errors, "uncaught errors").toEqual([]);
});
