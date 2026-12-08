import { useCallback, useEffect, useRef, useState } from "react";
import { Terminal } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";
import "@xterm/xterm/css/xterm.css";
import * as signalR from "@microsoft/signalr";
import { RefreshCw, Terminal as TerminalIcon } from "lucide-react";
import type { Server } from "../types";

interface WebTerminalProps {
  server: Server;
}

type ConnectionState = "connecting" | "connected" | "disconnected";

export function WebTerminal({ server }: WebTerminalProps) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const termRef = useRef<Terminal | null>(null);
  const fitAddonRef = useRef<FitAddon | null>(null);
  const connRef = useRef<signalR.HubConnection | null>(null);
  const stateRef = useRef<ConnectionState>("disconnected");

  const [connState, setConnState] = useState<ConnectionState>("connecting");
  const [statusNote, setStatusNote] = useState<string | null>(null);
  const [reconnectTick, setReconnectTick] = useState(0);

  const setStatus = useCallback((next: ConnectionState, note: string | null = null) => {
    stateRef.current = next;
    setConnState(next);
    setStatusNote(note);
  }, []);

  useEffect(() => {
    const container = containerRef.current;
    if (!container) return;

    let disposed = false;

    const term = new Terminal({
      cursorBlink: true,
      fontSize: 13,
      lineHeight: 1.25,
      fontFamily: "'JetBrains Mono', 'Fira Code', ui-monospace, SFMono-Regular, Menlo, monospace",
      theme: {
        background: "#090D16",
        foreground: "#E2E8F0",
        cursor: "#6366F1",
        cursorAccent: "#090D16",
        selectionBackground: "#334155",
        black: "#0F172A",
        red: "#F87171",
        green: "#34D399",
        yellow: "#FBBF24",
        blue: "#60A5FA",
        magenta: "#C084FC",
        cyan: "#22D3EE",
        white: "#E2E8F0",
        brightBlack: "#475569",
        brightRed: "#FCA5A5",
        brightGreen: "#6EE7B7",
        brightYellow: "#FDE68A",
        brightBlue: "#93C5FD",
        brightMagenta: "#D8B4FE",
        brightCyan: "#67E8F9",
        brightWhite: "#F8FAFC",
      },
    });

    const fitAddon = new FitAddon();
    term.loadAddon(fitAddon);
    term.open(container);
    fitAddon.fit();
    term.focus();

    termRef.current = term;
    fitAddonRef.current = fitAddon;

    const connection = new signalR.HubConnectionBuilder()
      .withUrl("/hubs/shell", { withCredentials: true })
      .configureLogging(signalR.LogLevel.Warning)
      .build();

    connRef.current = connection;

    connection.on("ReceiveShellOutput", (data: string) => {
      if (!disposed) {
        term.write(data);
      }
    });

    connection.on("ShellClosed", (reason: string) => {
      if (!disposed) {
        setStatus("disconnected", reason || "Session closed.");
        term.writeln(`\r\n\x1b[33m[${reason || "Session closed."}]\x1b[0m`);
      }
    });

    connection.onclose((err) => {
      if (!disposed && stateRef.current !== "disconnected") {
        const msg = err ? `Connection lost: ${err.message}` : "Disconnected.";
        setStatus("disconnected", msg);
        term.writeln(`\r\n\x1b[31m[${msg}]\x1b[0m`);
      }
    });

    const inputDisposable = term.onData((data) => {
      if (
        !disposed &&
        stateRef.current === "connected" &&
        connection.state === signalR.HubConnectionState.Connected
      ) {
        void connection.invoke("SendInput", data).catch(() => {});
      }
    });

    let resizeTimer: number | null = null;
    const handleResize = () => {
      if (disposed) return;
      if (resizeTimer !== null) window.clearTimeout(resizeTimer);
      resizeTimer = window.setTimeout(() => {
        if (disposed) return;
        try {
          fitAddon.fit();
          if (
            stateRef.current === "connected" &&
            connection.state === signalR.HubConnectionState.Connected
          ) {
            void connection.invoke("ResizeShell", term.cols, term.rows).catch(() => {});
          }
        } catch {
          // ignore fit errors when hidden
        }
      }, 60);
    };

    const resizeObserver = new ResizeObserver(handleResize);
    resizeObserver.observe(container);

    const start = async () => {
      setStatus("connecting", null);
      try {
        await connection.start();
        if (disposed) {
          await connection.stop();
          return;
        }
        fitAddon.fit();
        await connection.invoke("StartShell", server.id, term.cols, term.rows);
        if (!disposed && stateRef.current !== "disconnected") {
          setStatus("connected", null);
          term.focus();
        }
      } catch (err) {
        if (!disposed) {
          const msg = err instanceof Error ? err.message : String(err);
          setStatus("disconnected", msg);
          term.writeln(`\x1b[31mFailed to connect: ${msg}\x1b[0m`);
        }
      }
    };

    void start();

    return () => {
      disposed = true;
      if (resizeTimer !== null) window.clearTimeout(resizeTimer);
      resizeObserver.disconnect();
      inputDisposable.dispose();

      const conn = connRef.current;
      connRef.current = null;
      if (conn) {
        if (conn.state === signalR.HubConnectionState.Connected) {
          void conn
            .invoke("StopShell")
            .catch(() => {})
            .finally(() => {
              void conn.stop().catch(() => {});
            });
        } else {
          void conn.stop().catch(() => {});
        }
      }

      term.dispose();
      termRef.current = null;
      fitAddonRef.current = null;
    };
  }, [server.id, reconnectTick, setStatus]);

  return (
    <div className="terminal-surface flex h-full min-h-[55dvh] sm:min-h-[480px] flex-col overflow-hidden rounded-xl border border-subtle bg-[#090D16] shadow-lg">
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-slate-800 bg-slate-900/90 px-3 py-2.5 sm:px-4">
        <div className="flex min-w-0 flex-1 items-center gap-2.5 text-xs">
          <TerminalIcon className="h-3.5 w-3.5 shrink-0 text-indigo-400" />
          <span
            className={`h-2 w-2 shrink-0 rounded-full ${
              connState === "connected"
                ? "bg-emerald-400 shadow-[0_0_6px_rgba(52,211,153,0.7)]"
                : connState === "connecting"
                ? "animate-pulse bg-amber-400"
                : "bg-rose-500"
            }`}
          />
          <span className="truncate font-mono text-slate-200">
            {connState === "connected"
              ? `Connected to ${server.username}@${server.host}`
              : connState === "connecting"
              ? `Connecting to ${server.username}@${server.host}...`
              : `Disconnected${statusNote ? ` — ${statusNote}` : ""}`}
          </span>
        </div>

        <button
          onClick={() => setReconnectTick((t) => t + 1)}
          disabled={connState === "connecting"}
          className="inline-flex min-h-[34px] shrink-0 items-center gap-1.5 rounded-md border border-slate-700 bg-slate-800 px-2.5 py-1 text-xs font-medium text-slate-200 transition hover:bg-slate-700 disabled:opacity-50 cursor-pointer"
        >
          <RefreshCw className={`h-3 w-3 ${connState === "connecting" ? "animate-spin" : ""}`} />
          Reconnect
        </button>
      </div>

      <div
        ref={containerRef}
        onClick={() => termRef.current?.focus()}
        className="flex-1 overflow-hidden p-2"
      />
    </div>
  );
}
