import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { NotificationsView } from "./notifications-view";

export default async function NotificationsPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session) redirect("/");
  return <NotificationsView />;
}
