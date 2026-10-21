"use client";

import { HubConnectionBuilder, LogLevel, type HubConnection } from "@microsoft/signalr";
import { useEffect, useRef } from "react";
import { request } from "./http";

interface TicketAnswer {
  enabled: boolean;
  url?: string;
  ticket?: string;
}

const RETRY_MS = 15_000;

/** Signals the portal's hub sends: what changed, never the data (the browser asks the server for that). */
export interface LiveHandlers {
  /** What this person may do changed (they, or their whole client, may have been switched off). */
  onAccessChanged: () => void;
  /** A notification was added for the client. */
  onNotification: () => void;
  /** New punches or planned manning arrived for the client: the live dashboard is out of date. */
  onAttendance?: () => void;
}

const fetchTicket = () => request<TicketAnswer>("/api/live/ticket", { method: "POST" });

/**
 * Keeps the live line to the portal open while the page is. The ticket is fetched again each time the connection (re)opens, since a ticket
 * is short-lived. If live updates are off on the server, or the hub can't be reached, nothing happens: the pages work the same, just without
 * the instant updates (the bell polls instead).
 */
export function useLiveConnection(handlers: LiveHandlers) {
  const latest = useRef(handlers);
  useEffect(() => {
    latest.current = handlers;
  });

  useEffect(() => {
    let stopped = false;
    let connection: HubConnection | null = null;
    let retry: ReturnType<typeof setTimeout> | undefined;

    async function open() {
      try {
        const first = await fetchTicket();
        if (stopped || !first.enabled || !first.url) return;

        const next = new HubConnectionBuilder()
          .withUrl(first.url, {
            // Called for every negotiate, including automatic reconnects, so it never presents an expired ticket.
            accessTokenFactory: async () => (await fetchTicket()).ticket ?? "",
            withCredentials: false,
          })
          .withAutomaticReconnect()
          .configureLogging(LogLevel.None)
          .build();
        next.on("AccessChanged", () => latest.current.onAccessChanged());
        next.on("Notification", () => latest.current.onNotification());
        next.on("AttendanceUpdated", () => latest.current.onAttendance?.());
        connection = next;
        await next.start();
      } catch {
        // Not reachable right now (or signed out): try again later unless the page has gone.
        if (!stopped) retry = setTimeout(open, RETRY_MS);
      }
    }

    void open();
    return () => {
      stopped = true;
      if (retry) clearTimeout(retry);
      void connection?.stop();
    };
  }, []);
}
