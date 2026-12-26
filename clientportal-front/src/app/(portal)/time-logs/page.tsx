import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { TimeLogsView } from "./time-logs-view";

export default async function TimeLogsPage() {
  const me = await requireUser(P.timeLogsView);
  return <TimeLogsView me={me} />;
}
