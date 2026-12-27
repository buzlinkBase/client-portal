"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bff } from "./http";
import type { Posting } from "./types";

export const usePosting = () => useQuery({ queryKey: ["posting"], queryFn: () => bff<Posting>("posting") });

/** Any change under `portal/posting`; the personnel page shows the same assignments, so both are asked for again. */
export function usePostingAction() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (v: { path: string; method: "POST" | "PUT" | "DELETE"; json?: unknown }) => bff(`posting/${v.path}`, { method: v.method, json: v.json }),
    onSuccess: () => Promise.all([["posting"], ["personnel"], ["sites"]].map((queryKey) => client.invalidateQueries({ queryKey }))),
  });
}
