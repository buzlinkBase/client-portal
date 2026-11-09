import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { SESSION_COOKIE, openSession } from "@/server/session";
import { ActivityView } from "./activity-view";

export default async function ActivityPage() {
  const session = await openSession((await cookies()).get(SESSION_COOKIE)?.value);
  if (!session || !session.user.isClientAdmin) redirect("/");
  return <ActivityView />;
}
