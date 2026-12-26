import { notFound } from "next/navigation";
import { P } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { GuardView } from "./guard-view";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export default async function GuardAnalyticsPage({ params }: { params: Promise<{ guardId: string }> }) {
  await requireUser(P.timeLogsView);
  const { guardId } = await params;
  if (!GUID.test(guardId)) notFound();
  return <GuardView guardId={guardId} />;
}
