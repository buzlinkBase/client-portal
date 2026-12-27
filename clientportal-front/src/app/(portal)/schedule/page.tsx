import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { ScheduleView } from "./schedule-view";

export default async function SchedulePage() {
  await requireUser(P.scheduleManage);
  return <ScheduleView />;
}
