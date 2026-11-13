import { cookies } from "next/headers";
import { notFound, redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { GuardView } from "./guard-view";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export default async function GuardAnalyticsPage({ params }: { params: Promise<{ guardId: string }> }) {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.timeLogsView)) redirect("/");
  const { guardId } = await params;
  if (!GUID.test(guardId)) notFound();
  return <GuardView guardId={guardId} />;
}
