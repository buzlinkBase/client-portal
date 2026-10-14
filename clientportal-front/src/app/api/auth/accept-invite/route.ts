import type { NextRequest } from "next/server";
import { openSessionRoute } from "@/server/auth-routes";

export const POST = (request: NextRequest) => openSessionRoute(request, "auth/accept-invite");
