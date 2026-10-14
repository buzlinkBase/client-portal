import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { P, can } from "@/lib/permissions";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { NoticesView } from "./notices-view";

export default async function NoticesPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !can(session.user, P.noticesView)) redirect("/");
  return <NoticesView />;
}
