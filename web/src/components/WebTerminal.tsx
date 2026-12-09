import { useCallback, useEffect, useLayoutEffect, useRef, useState } from "react";
import { Terminal, type ITheme } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";
import "@xterm/xterm/css/xterm.css";
import * as signalR from "@microsoft/signalr";
import {
  RefreshCw,
  Server as ServerIcon,
  SquareTerminal,
  Terminal as TerminalIcon,
} from "lucide-react";
import type { ThemeId } from "../themes/themes";
import type { Server } from "../types";

interface WebTerminalProps {
  server: Server;
  theme: ThemeId;
  containerName?: string;
  appName?: string;
  onOpenHostShell?: () => void;
}

type ConnectionState = "connecting" | "connected" | "disconnected";

function readTerminalTheme(container: HTMLElement): ITheme {
  const styles = getComputedStyle(container);
  const color = (token: string) => styles.getPropertyValue(token).trim();

  return {
    background: color("--bg-code"),
    foreground: color("--text-code"),
    cursor: color("--terminal-cursor"),
    cursorAccent: color("--bg-code"),
    selectionBackground: color("--border-strong"),
    scrollbarSliderBackground: color("--scrollbar-thumb"),
    scrollbarSliderHoverBackground: color("--scrollbar-thumb-hover"),
    scrollbarSliderActiveBackground: color("--scrollbar-thumb-hover"),
    black: color("--terminal-black"),
    red: color("--terminal-red"),
    green: color("--terminal-green"),
    yellow: color("--terminal-yellow"),
    blue: color("--terminal-blue"),
    magenta: color("--terminal-magenta"),
    cyan: color("--terminal-cyan"),
    white: color("--terminal-white"),
    brightBlack: color("--terminal-bright-black"),
    brightRed: color("--terminal-bright-red"),
    brightGreen: color("--terminal-bright-green"),
    brightYellow: color("--terminal-bright-yellow"),
    brightBlue: color("--terminal-bright-blue"),
    brightMagenta: color("--terminal-bright-magenta"),
    brightCyan: color("--terminal-bright-cyan"),
    brightWhite: color("--terminal-bright-white"),
  };
}

export function WebTerminal({
  server,
  theme,
  containerName,
  appName,
  onOpenHostShell,
}: WebTerminalProps) {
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
      theme: readTerminalTheme(container),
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
        await connection.invoke(
          "StartShell",
          server.id,
          term.cols,
          term.rows,
          containerName ?? null
        );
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
  }, [server.id, containerName, reconnectTick, setStatus]);

  useLayoutEffect(() => {
    const term = termRef.current;
    const container = containerRef.current;
    if (term && container) {
      term.options.theme = readTerminalTheme(container);
    }
  }, [theme]);

  return (
    <div className="terminal-surface flex h-full min-h-[55dvh] sm:min-h-[480px] flex-col overflow-hidden rounded-xl border border-code-border bg-code shadow-lg">
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-code-border bg-code-header px-3 py-2.5 sm:px-4">
        <div className="flex min-w-0 flex-1 items-center gap-2.5 text-xs">
          <TerminalIcon className="h-3.5 w-3.5 shrink-0 text-info" />
          <span
            className={`h-2 w-2 shrink-0 rounded-full ${
              connState === "connected"
                ? "bg-success shadow-[0_0_6px] shadow-success/70"
                : connState === "connecting"
                ? "animate-pulse bg-warning"
                : "bg-danger"
            }`}
          />
          <span className="truncate font-mono text-code-text">
            {connState === "connected"
              ? `Connected to ${server.username}@${server.host}`
              : connState === "connecting"
              ? `Connecting to ${server.username}@${server.host}...`
              : `Disconnected${statusNote ? ` — ${statusNote}` : ""}`}
          </span>

          {containerName && (
            <span
              title={
                appName
                  ? `${appName} • Container ${containerName}`
                  : `Container ${containerName}`
              }
              className="inline-flex shrink-0 items-center gap-1 rounded-full bg-info/15 px-2 py-1 font-mono text-[11px] text-info ring-1 ring-info/40"
            >
              <SquareTerminal className="h-3 w-3 shrink-0" />
              <span className="truncate">Container: {containerName}</span>
            </span>
          )}
        </div>

        <div className="flex shrink-0 items-center gap-2">
          {containerName && onOpenHostShell && (
            <button
              onClick={onOpenHostShell}
              title={
                appName
                  ? `Switch back to the host shell (${server.username}@${server.host})`
                  : "Switch back to Host Shell"
              }
              className="inline-flex min-h-[34px] shrink-0 items-center gap-1.5 rounded-md border border-code-border bg-code px-2.5 py-1 text-xs font-medium text-code-text transition hover:bg-code-header hover:border-strong cursor-pointer"
            >
              <ServerIcon className="h-3 w-3" />
              Host Shell
            </button>
          )}

          <button
            onClick={() => setReconnectTick((t) => t + 1)}
            disabled={connState === "connecting"}
            className="inline-flex min-h-[34px] shrink-0 items-center gap-1.5 rounded-md border border-code-border bg-code px-2.5 py-1 text-xs font-medium text-code-text transition hover:bg-code-header hover:border-strong disabled:opacity-50 cursor-pointer"
          >
            <RefreshCw className={`h-3 w-3 ${connState === "connecting" ? "animate-spin" : ""}`} />
            Reconnect
          </button>
        </div>
      </div>

      <div
        ref={containerRef}
        onClick={() => termRef.current?.focus()}
        className="flex-1 overflow-hidden p-2"
      />
    </div>
  );
}
