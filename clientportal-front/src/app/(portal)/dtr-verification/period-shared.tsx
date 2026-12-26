import { Tag } from "antd";
import dayjs from "dayjs";
import type { DtrPeriod } from "@/lib/types";

export const periodSpan = (p: DtrPeriod) => `${dayjs(p.from).format("MMM D")} – ${dayjs(p.to).format("MMM D, YYYY")}`;

export const deploymentLabel = (p: DtrPeriod) => (p.deploymentRole === "Regular" ? "Regular (relievers included)" : (p.deploymentRole ?? "All types"));

export function PeriodStatusTag({ period }: { period: DtrPeriod }) {
  if (period.status === "SignedOff")
    return (
      <Tag color="green">
        Signed off by {period.signedOffBy}
        {period.signedOffAt ? ` · ${dayjs(period.signedOffAt).format("MMM D, YYYY")}` : ""}
      </Tag>
    );
  return <Tag color="blue">{period.signOffRequired ? "Waiting for sign-off" : "Sign-off optional"}</Tag>;
}
