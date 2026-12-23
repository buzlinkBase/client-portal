"use client";

import { HttpTransportType, HubConnectionBuilder, LogLevel, type HubConnection } from "@microsoft/signalr";
import { useEffect, useRef } from "react";
import { request } from "./http";

interface TicketAnswer {
  enabled: boolean;
  url?: string;
  ticket?: string;
  expiresInSeconds?: number;
}

const RETRY_MS = 15_000;
/** A ticket is renewed this long before it expires, so a connection never presents one that runs out mid-handshake. */
const RENEW_MARGIN_MS = 30_000;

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
 * Keeps the live line to the portal open while the page is. A ticket is signed and valid for its whole lifetime, so it is fetched once and
 * reused until shortly before it expires, not on every handshake. Only WebSockets are used: the fallbacks ask for a ticket on every request.
 * If live updates are off on the server, or the hub can't be reached, nothing changes for the person: the pages work the same, just without
 * the instant updates (the bell polls instead), and the line is tried again a little later.
 */
export function useLiveConnection(handlers: LiveHandlers, enabled = true) {
  const latest = useRef(handlers);
  useEffect(() => {
    latest.current = handlers;
  });

  useEffect(() => {
    if (!enabled) return;
    let stopped = false;
    let connection: HubConnection | null = null;
    let retry: ReturnType<typeof setTimeout> | undefined;
    let cached: { ticket: string; renewAt: number } | null = null;

    async function ticket(): Promise<TicketAnswer> {
      const answer = await fetchTicket();
      if (answer.ticket) {
        const lifetime = (answer.expiresInSeconds ?? 120) * 1000;
        cached = { ticket: answer.ticket, renewAt: Date.now() + Math.max(0, lifetime - RENEW_MARGIN_MS) };
      }
      return answer;
    }

    async function currentTicket(): Promise<string> {
      if (cached && Date.now() < cached.renewAt) return cached.ticket;
      return (await ticket()).ticket ?? "";
    }

    function later() {
      if (!stopped) retry = setTimeout(open, RETRY_MS);
    }

    async function open() {
      try {
        const first = await ticket();
        if (stopped || !first.enabled || !first.url) return;

        const next = new HubConnectionBuilder()
          .withUrl(first.url, {
            transport: HttpTransportType.WebSockets,
            // Straight to the WebSocket: with several API instances behind a balancer, a negotiate request and the connect after it may reach different ones.
            skipNegotiation: true,
            // Called for every handshake, including automatic reconnects; the cached ticket is reused while it is still good.
            accessTokenFactory: currentTicket,
            withCredentials: false,
          })
          .withAutomaticReconnect([0, 2_000, 10_000, 30_000])
          .configureLogging(LogLevel.None)
          .build();
        next.on("AccessChanged", () => latest.current.onAccessChanged());
        next.on("Notification", () => latest.current.onNotification());
        next.on("AttendanceUpdated", () => latest.current.onAttendance?.());
        // Automatic reconnecting gave up (the API was down for a while): start over with a fresh ticket later.
        next.onclose(() => {
          cached = null;
          if (connection === next) connection = null;
          later();
        });
        connection = next;
        await next.start();
      } catch {
        // Not reachable right now (or signed out): try again later unless the page has gone.
        cached = null;
        later();
      }
    }

    void open();
    return () => {
      stopped = true;
      if (retry) clearTimeout(retry);
      void connection?.stop();
    };
  }, [enabled]);
}
