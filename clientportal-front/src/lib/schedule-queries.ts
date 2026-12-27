"use client";

import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bff } from "./http";
import type { ScheduleCell, ScheduleGrid, ScheduleRequest, ScheduleRequestDetail, SubmittedSchedule } from "./types";

export const useScheduleGrid = (from: string, to: string, propertyId?: string) =>
  useQuery({
    queryKey: ["schedule", "grid", from, to, propertyId ?? null],
    queryFn: () => {
      const query = new URLSearchParams({ from, to });
      if (propertyId) query.set("propertyId", propertyId);
      return bff<ScheduleGrid>(`schedule/grid?${query}`);
    },
    placeholderData: keepPreviousData,
  });

export const useScheduleRequests = () => useQuery({ queryKey: ["schedule", "requests"], queryFn: () => bff<ScheduleRequest[]>("schedule/requests") });

/** Read when the person starts editing, so they change what the request holds now. */
export const fetchScheduleRequest = (id: string) => bff<ScheduleRequestDetail>(`schedule/requests/${id}`);

/** Sending or withdrawing changes what is pending, so the grid and the list are both read again, also after a refusal. */
function useScheduleChange<T, R>(change: (input: T) => Promise<R>) {
  const client = useQueryClient();
  return useMutation({ mutationFn: change, onSettled: () => client.invalidateQueries({ queryKey: ["schedule"] }) });
}

export const useSubmitSchedule = () =>
  useScheduleChange((body: { cells: ScheduleCell[]; note?: string }) => bff<SubmittedSchedule>("schedule/requests", { method: "POST", json: body }));

/** Every day the waiting request should now hold: days left out are taken back. */
export const useUpdateSchedule = () =>
  useScheduleChange(({ id, ...body }: { id: string; cells: ScheduleCell[]; note?: string }) =>
    bff<SubmittedSchedule>(`schedule/requests/${id}`, { method: "PUT", json: body }),
  );

export const useWithdrawSchedule = () => useScheduleChange((id: string) => bff(`schedule/requests/${id}/withdraw`, { method: "POST" }));
