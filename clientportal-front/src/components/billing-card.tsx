"use client";

import Link from "next/link";
import dayjs from "dayjs";
import { Card } from "@/components/blocks";
import { peso } from "@/lib/format";
import { useBillingSummary } from "@/lib/queries";

/** The overview's billing figures: what is due, what of it is overdue, and the next due date, with a link to the bills. */
export function BillingCard() {
  const summary = useBillingSummary();
  const s = summary.data;
  if (!s) return null;

  return (
    <Card title="Billing" extra={<Link href="/billing">Bills &amp; payments</Link>}>
      <div className="grid grid-cols-2 gap-3">
        <div>
          <div className="text-xs text-gray-500">Balance due</div>
          <div className="text-lg font-semibold">{peso(s.balance)}</div>
        </div>
        <div>
          <div className="text-xs text-gray-500">Overdue</div>
          <div className={`text-lg font-medium ${s.overdue > 0 ? "text-red-600" : ""}`}>{peso(s.overdue)}</div>
        </div>
        <div>
          <div className="text-xs text-gray-500">Bills to pay</div>
          <div className="font-medium">{s.openBills}</div>
        </div>
        <div>
          <div className="text-xs text-gray-500">Next due date</div>
          <div className="font-medium">{s.nextDue ? dayjs(s.nextDue).format("MMM D, YYYY") : "—"}</div>
        </div>
      </div>
    </Card>
  );
}
