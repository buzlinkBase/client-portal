import type { NextRequest } from "next/server";
import { proxyCsv } from "@/server/csv-download";

export function GET(request: NextRequest) {
  return proxyCsv(request, {
    apiPath: "dtr/export.csv",
    params: ["from", "to", "siteId", "postId", "shift", "guard", "status", "flagged", "anomalous"],
    fallbackName: "time-logs.csv",
  });
}
