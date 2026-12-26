import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { AnalyticsView } from "./analytics-view";

export default async function AnalyticsPage() {
  await requireUser(P.timeLogsView);
  return <AnalyticsView />;
}
