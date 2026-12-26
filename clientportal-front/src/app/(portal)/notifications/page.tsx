import { requireUser } from "@/server/page";
import { NotificationsView } from "./notifications-view";

export default async function NotificationsPage() {
  await requireUser();
  return <NotificationsView />;
}
