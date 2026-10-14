import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { TimeLogsView } from "./time-logs-view";

export default async function TimeLogsPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.timeLogsView)) redirect("/");
  return <TimeLogsView me={session.user} />;
}
