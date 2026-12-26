import { BillingCard } from "@/components/billing-card";
import { P, can } from "@/lib/permissions";
import { requireUser } from "@/server/page";
import { DashboardView } from "./dashboard-view";

export default async function OverviewPage() {
  const me = await requireUser();
  if (can(me, P.timeLogsView)) return <DashboardView me={me} />;
  return (
    <div className="flex flex-col gap-4">
      <div className="cp-card p-6">
        <h1 className="m-0 text-xl font-semibold">Welcome, {me.fullName}</h1>
        <p className="mt-2 text-gray-500">Time records and service updates will appear here as your company&apos;s sections are switched on.</p>
      </div>
      {can(me, P.invoicesView) ? <BillingCard /> : null}
    </div>
  );
}
