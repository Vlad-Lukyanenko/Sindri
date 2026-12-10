import { useEffect, useMemo, useRef, useState } from "react";
import {
  ArrowDownToLine,
  Download,
  Search,
  Terminal,
  Trash2,
  X,
} from "lucide-react";
import { terminalHub, type StreamHandle } from "../terminalHub";
import type { TerminalChunk, TerminalSession } from "../types";

interface TerminalDrawerProps {
  session: TerminalSession;
  onClose: () => void;
  onDockerInstalled: (serverId: string) => void;
  onDockerUninstalled: (serverId: string) => void;
  onServiceDeployed: (serverId: string) => void;
  onAppDeployed: (serverId: string) => void;
}

const MAX_BUFFER_LINES = 5000;
const ERROR_PATTERN = /error|failed|fatal|denied|cannot|exception/i;

// Log-level classification (checked against the message part of a line).
const LEVEL_PATTERNS = {
  error: /\b(ERROR|FATAL|ERR|Exception|panic)\b/i,
  warn: /\b(WARN|WARNING)\b/i,
  info: /\bINFO\b/i,
  debug: /\b(DEBUG|TRACE)\b/i,
} as const;

type LevelFilter = "all" | "error" | "warn" | "info" | "debug";

const LEVEL_OPTIONS: Array<{ value: LevelFilter; label: string }> = [
  { value: "all", label: "All" },
  { value: "error", label: "Error" },
  { value: "warn", label: "Warn" },
  { value: "info", label: "Info" },
  { value: "debug", label: "Debug" },
];

// Deterministic semantic palette for Compose service names. These are the
// terminal-surface tokens defined in index.css, so they follow the active theme.
const SERVICE_COLORS = [
  "var(--terminal-cyan)",
  "var(--terminal-green)",
  "var(--terminal-magenta)",
  "var(--terminal-yellow)",
  "var(--terminal-blue)",
  "var(--terminal-bright-cyan)",
  "var(--terminal-bright-green)",
  "var(--terminal-bright-blue)",
  "var(--terminal-red)",
];

// `docker compose logs --no-color` prefixes each line with `<service> | `.
const SERVICE_PREFIX_PATTERN = /^([^\s|]+)\s*\|\s(.*)$/;

interface LogLine {
  index: number;
  text: string;
  stream: TerminalChunk["stream"];
  service: string | null;
  message: string;
  level: LevelFilter | null;
}

function getChunkColorClass(chunk: TerminalChunk): string {
  const hasNonZeroExit =
    Boolean(chunk.isCompleted) &&
    typeof chunk.exitCode === "number" &&
    chunk.exitCode !== 0;

  if (hasNonZeroExit || ERROR_PATTERN.test(chunk.text)) {
    return "text-danger";
  }

  if (chunk.stream === "system") {
    return "text-info";
  }

  if (chunk.stream === "stderr") {
    return "text-code-muted";
  }

  return "text-code-text";
}

function getSessionKey(session: TerminalSession): string {
  switch (session.mode) {
    case "install-docker":
      return `install-docker:${session.serverId}`;
    case "uninstall-docker":
      return `uninstall-docker:${session.serverId}:${session.wipeData ? "wipe" : "keep"}`;
    case "container-logs":
      return `container-logs:${session.serverId}:${session.containerId}`;
    case "stack-logs":
      return `stack-logs:${session.serverId}:${session.appId}`;
    case "deploy-service":
      return `deploy-service:${session.serverId}:${session.serviceType}:${session.instanceName}`;
    case "rollback-app":
      return `rollback-app:${session.serverId}:${session.appId}`;
  }
}

function classifyLevel(message: string): LevelFilter | null {
  if (LEVEL_PATTERNS.error.test(message)) return "error";
  if (LEVEL_PATTERNS.warn.test(message)) return "warn";
  if (LEVEL_PATTERNS.info.test(message)) return "info";
  if (LEVEL_PATTERNS.debug.test(message)) return "debug";
  return null;
}

function parseServiceLine(text: string): { service: string | null; message: string } {
  const match = SERVICE_PREFIX_PATTERN.exec(text);
  if (match) {
    return { service: match[1], message: match[2] };
  }
  return { service: null, message: text };
}

function hashString(value: string): number {
  let hash = 0;
  for (let i = 0; i < value.length; i++) {
    hash = (hash * 31 + value.charCodeAt(i)) >>> 0;
  }
  return hash;
}

function serviceColor(name: string): string {
  return SERVICE_COLORS[hashString(name) % SERVICE_COLORS.length];
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

function splitMatches(
  text: string,
  regex: RegExp | null
): Array<{ chunk: string; match: boolean }> {
  if (!regex) {
    return [{ chunk: text, match: false }];
  }

  const parts: Array<{ chunk: string; match: boolean }> = [];
  const global =
    regex.flags.includes("g") ? regex : new RegExp(regex.source, `${regex.flags}g`);
  let lastIndex = 0;
  let match: RegExpExecArray | null;

  while ((match = global.exec(text)) !== null) {
    if (match.index > lastIndex) {
      parts.push({ chunk: text.slice(lastIndex, match.index), match: false });
    }
    if (match[0].length === 0) {
      global.lastIndex++;
      continue;
    }
    parts.push({ chunk: match[0], match: true });
    lastIndex = match.index + match[0].length;
  }

  parts.push({ chunk: text.slice(lastIndex), match: false });
  return parts;
}

function levelColorClass(level: LevelFilter | null): string {
  switch (level) {
    case "error":
      return "text-danger";
    case "warn":
      return "text-warning";
    default:
      return "text-code-text";
  }
}

function formatTimestamp(date: Date): string {
  const p = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${p(date.getMonth() + 1)}-${p(date.getDate())}-${p(
    date.getHours()
  )}${p(date.getMinutes())}${p(date.getSeconds())}`;
}

export function TerminalDrawer({
  session,
  onClose,
  onDockerInstalled,
  onDockerUninstalled,
  onServiceDeployed,
  onAppDeployed,
}: TerminalDrawerProps) {
  const [chunks, setChunks] = useState<TerminalChunk[]>([]);
  const [streaming, setStreaming] = useState(true);
  const [autoScroll, setAutoScroll] = useState(true);

  const [search, setSearch] = useState("");
  const [regexMode, setRegexMode] = useState(false);
  const [caseSensitive, setCaseSensitive] = useState(false);
  const [level, setLevel] = useState<LevelFilter>("all");
  const [serviceFilter, setServiceFilter] = useState<string>("all");

  const handleRef = useRef<StreamHandle | null>(null);
  const scrollRef = useRef<HTMLDivElement | null>(null);

  const sessionRef = useRef(session);
  sessionRef.current = session;

  const callbacksRef = useRef({
    onDockerInstalled,
    onDockerUninstalled,
    onServiceDeployed,
    onAppDeployed,
  });
  callbacksRef.current = {
    onDockerInstalled,
    onDockerUninstalled,
    onServiceDeployed,
    onAppDeployed,
  };

  const sessionKey = getSessionKey(session);
  const isStackLogs = session.mode === "stack-logs";
  const isLogsMode = session.mode === "container-logs" || isStackLogs;

  useEffect(() => {
    const activeSession = sessionRef.current;
    setChunks([]);
    setStreaming(true);
    setSearch("");
    setRegexMode(false);
    setCaseSensitive(false);
    setLevel("all");
    setServiceFilter("all");
    setAutoScroll(true);

    let cancelled = false;
    const isLog = activeSession.mode === "container-logs" || activeSession.mode === "stack-logs";

    const callbacks = {
      onChunk: (chunk: TerminalChunk) => {
        if (cancelled) return;
        setChunks((prev) => {
          const next = [...prev, chunk];
          return isLog && next.length > MAX_BUFFER_LINES
            ? next.slice(next.length - MAX_BUFFER_LINES)
            : next;
        });
        if (chunk.isCompleted) {
          setStreaming(false);
          void handleRef.current?.stop();
        }
        if (chunk.dockerInstalled === true) {
          callbacksRef.current.onDockerInstalled(activeSession.serverId);
        } else if (
          chunk.dockerInstalled === false &&
          activeSession.mode === "uninstall-docker"
        ) {
          callbacksRef.current.onDockerUninstalled(activeSession.serverId);
        }
        if (chunk.serviceDeployed) {
          callbacksRef.current.onServiceDeployed(activeSession.serverId);
        }
        if (chunk.appDeployed !== undefined && chunk.appDeployed !== null) {
          callbacksRef.current.onAppDeployed(activeSession.serverId);
        }
      },
      onComplete: () => {
        if (!cancelled) {
          setStreaming(false);
        }
      },
      onError: (err: string) => {
        if (!cancelled) {
          setChunks((prev) => [
            ...prev,
            {
              stream: "stderr",
              text: err,
              timestamp: new Date().toISOString(),
              isCompleted: true,
            },
          ]);
          setStreaming(false);
        }
      },
    };

    const handle =
      activeSession.mode === "install-docker"
        ? terminalHub.streamDockerInstall(activeSession.serverId, callbacks)
        : activeSession.mode === "uninstall-docker"
        ? terminalHub.streamDockerUninstall(
            activeSession.serverId,
            activeSession.wipeData,
            callbacks
          )
        : activeSession.mode === "deploy-service"
        ? terminalHub.streamDeployService(
            activeSession.serverId,
            activeSession.serviceType,
            activeSession.instanceName,
            activeSession.parameters,
            callbacks
          )
        : activeSession.mode === "rollback-app"
        ? terminalHub.streamRollbackApp(
            activeSession.serverId,
            activeSession.appId,
            callbacks
          )
        : activeSession.mode === "stack-logs"
        ? terminalHub.streamAppStackLogs(
            activeSession.serverId,
            activeSession.appId,
            300,
            callbacks
          )
        : terminalHub.streamContainerLogs(
            activeSession.serverId,
            activeSession.containerId,
            100,
            callbacks
          );

    handleRef.current = handle;

    return () => {
      cancelled = true;
      handleRef.current = null;
      void handle.stop();
    };
  }, [sessionKey]);

  useEffect(() => {
    if (autoScroll) {
      const element = scrollRef.current;
      if (element) {
        element.scrollTop = element.scrollHeight;
      }
    }
  }, [chunks, autoScroll]);

  const handleScroll = () => {
    const element = scrollRef.current;
    if (!element) return;
    const nearBottom =
      element.scrollHeight - element.scrollTop - element.clientHeight < 48;
    if (nearBottom !== autoScroll) {
      setAutoScroll(nearBottom);
    }
  };

  const handleClose = () => {
    const handle = handleRef.current;
    handleRef.current = null;
    if (handle) {
      void handle.stop();
    }
    onClose();
  };

  // --- Log filtering pipeline (container + stack modes) ---
  const activeRegex = useMemo<RegExp | null>(() => {
    if (!search) return null;
    try {
      return regexMode
        ? new RegExp(search, caseSensitive ? "" : "i")
        : new RegExp(escapeRegExp(search), caseSensitive ? "" : "i");
    } catch {
      return null;
    }
  }, [search, regexMode, caseSensitive]);

  const invalidRegex = regexMode && search !== "" && activeRegex === null;

  const lines = useMemo<LogLine[]>(() => {
    if (!isLogsMode) return [];
    return chunks.map((chunk, index) => {
      const { service, message } = isStackLogs
        ? parseServiceLine(chunk.text)
        : { service: null, message: chunk.text };
      return {
        index,
        text: chunk.text,
        stream: chunk.stream,
        service,
        message,
        level: classifyLevel(message),
      };
    });
  }, [chunks, isLogsMode, isStackLogs]);

  const services = useMemo(
    () =>
      Array.from(new Set(lines.map((line) => line.service).filter((s): s is string => Boolean(s)))),
    [lines]
  );

  const filtered = useMemo(() => {
    return lines.filter((line) => {
      if (level !== "all" && line.level !== level) return false;
      if (isStackLogs && serviceFilter !== "all" && line.service !== serviceFilter) return false;
      if (activeRegex && !activeRegex.test(line.message)) return false;
      return true;
    });
  }, [lines, level, isStackLogs, serviceFilter, activeRegex]);

  const downloadBaseName = (() => {
    switch (session.mode) {
      case "stack-logs":
        return session.name;
      case "container-logs":
        return session.logName ?? session.containerId;
      default:
        return "terminal";
    }
  })();

  const handleDownload = () => {
    const text = filtered.length > 0 ? filtered.map((line) => line.text).join("\n") + "\n" : "";
    const blob = new Blob([text], { type: "text/plain;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const name = `${downloadBaseName.replace(/[^\w.-]+/g, "_")}-${formatTimestamp(new Date())}.log`;
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = name;
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
    URL.revokeObjectURL(url);
  };

  const renderHighlighted = (text: string) => {
    if (!activeRegex) {
      return text;
    }
    return splitMatches(text, activeRegex).map((part, index) =>
      part.match ? (
        <mark
          key={index}
          className="rounded-[2px] bg-warning/40 text-code-text"
        >
          {part.chunk}
        </mark>
      ) : (
        <span key={index}>{part.chunk}</span>
      )
    );
  };

  return (
    <div className="fixed inset-0 z-50 flex items-end justify-center bg-[var(--overlay-backdrop)] backdrop-blur-xs sm:items-center sm:p-6">
      <div className="terminal-surface relative flex h-[85dvh] sm:h-[75dvh] max-h-[90dvh] w-full max-w-5xl flex-col overflow-hidden rounded-t-xl border border-code-border bg-code pb-[env(safe-area-inset-bottom)] shadow-2xl sm:rounded-xl sm:pb-0">
        <div className="flex flex-wrap items-center justify-between gap-2 border-b border-code-border bg-code-header px-3 py-3 sm:px-4">
          <div className="flex min-w-0 flex-1 items-center gap-2.5">
            <Terminal className="h-4 w-4 shrink-0 text-info" />
            <div className="min-w-0">
              <div className="flex items-center gap-2">
                <h3 className="truncate text-sm font-semibold text-code-text">
                  {session.title}
                </h3>
                {streaming ? (
                  <span className="inline-flex shrink-0 items-center gap-1.5 rounded-full bg-success/15 px-2 py-0.5 text-[10px] font-medium text-success">
                    <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-success" />
                    Live
                  </span>
                ) : (
                  <span className="shrink-0 rounded-full bg-code px-2 py-0.5 text-[10px] font-medium text-code-muted">
                    Ended
                  </span>
                )}
              </div>
              <p className="truncate font-mono text-[11px] text-code-muted">
                {session.subtitle}
              </p>
            </div>
          </div>

          <div className="flex shrink-0 flex-wrap items-center gap-1.5">
            <button
              onClick={() => setAutoScroll((v) => !v)}
              title="Toggle auto-scroll"
              className={`inline-flex min-h-[34px] items-center gap-1 rounded-md px-2.5 py-1.5 text-xs font-medium transition cursor-pointer ${
                autoScroll
                  ? "bg-info/20 text-info ring-1 ring-info/40"
                  : "bg-code text-code-muted hover:text-code-text"
              }`}
            >
              <ArrowDownToLine className="h-3.5 w-3.5" />
              <span className="hidden sm:inline">Auto-scroll</span>
            </button>

            {isLogsMode && (
              <button
                onClick={handleDownload}
                title="Download logs"
                className="inline-flex min-h-[34px] items-center gap-1 rounded-md bg-code px-2.5 py-1.5 text-xs font-medium text-code-muted hover:text-code-text hover:ring-1 hover:ring-code-border cursor-pointer"
              >
                <Download className="h-3.5 w-3.5" />
                <span className="hidden sm:inline">Download</span>
              </button>
            )}

            <button
              onClick={() => setChunks([])}
              title="Clear console"
              className="inline-flex min-h-[34px] items-center gap-1 rounded-md bg-code px-2.5 py-1.5 text-xs font-medium text-code-muted hover:ring-1 hover:ring-code-border cursor-pointer"
            >
              <Trash2 className="h-3.5 w-3.5" />
              <span className="hidden sm:inline">Clear</span>
            </button>

            <button
              onClick={handleClose}
              title="Close terminal"
              className="inline-flex min-h-[34px] items-center gap-1 rounded-md bg-code px-2.5 py-1.5 text-xs font-medium text-code-muted hover:bg-danger/20 hover:text-danger cursor-pointer"
            >
              <X className="h-3.5 w-3.5" />
              Close
            </button>
          </div>
        </div>

        {isLogsMode && (
          <div className="flex flex-wrap items-center gap-2 border-b border-code-border bg-code-header px-3 py-2 sm:px-4">
            <div
              className={`flex min-w-[180px] flex-1 items-center gap-1.5 rounded-md border bg-code px-2 py-1.5 ${
                invalidRegex ? "border-danger ring-1 ring-danger/40" : "border-code-border"
              }`}
            >
              <Search className="h-3.5 w-3.5 shrink-0 text-code-muted" />
              <input
                type="text"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="Search logs..."
                aria-invalid={invalidRegex}
                className="min-w-0 flex-1 bg-transparent text-xs text-code-text placeholder:text-code-muted focus:outline-none"
              />
              {search && (
                <button
                  type="button"
                  onClick={() => setSearch("")}
                  title="Clear search"
                  className="text-code-muted hover:text-code-text cursor-pointer"
                >
                  <X className="h-3.5 w-3.5" />
                </button>
              )}
            </div>

            <button
              type="button"
              onClick={() => setRegexMode((v) => !v)}
              title="Regex mode"
              className={`inline-flex min-h-[30px] items-center rounded-md px-2 py-1 font-mono text-xs font-medium transition cursor-pointer ${
                regexMode
                  ? "bg-accent/20 text-accent-text ring-1 ring-accent/40"
                  : "bg-code text-code-muted hover:text-code-text"
              }`}
            >
              .*
            </button>

            <button
              type="button"
              onClick={() => setCaseSensitive((v) => !v)}
              title="Case-sensitive"
              className={`inline-flex min-h-[30px] items-center rounded-md px-2 py-1 text-xs font-semibold transition cursor-pointer ${
                caseSensitive
                  ? "bg-accent/20 text-accent-text ring-1 ring-accent/40"
                  : "bg-code text-code-muted hover:text-code-text"
              }`}
            >
              Aa
            </button>

            <div className="flex items-center gap-1">
              {LEVEL_OPTIONS.map((option) => (
                <button
                  key={option.value}
                  type="button"
                  onClick={() => setLevel(option.value)}
                  className={`inline-flex min-h-[30px] items-center rounded-md px-2 py-1 text-xs font-medium transition cursor-pointer ${
                    level === option.value
                      ? "bg-info/20 text-info ring-1 ring-info/40"
                      : "bg-code text-code-muted hover:text-code-text"
                  }`}
                >
                  {option.label}
                </button>
              ))}
            </div>

            {isStackLogs && services.length > 0 && (
              <select
                value={serviceFilter}
                onChange={(e) => setServiceFilter(e.target.value)}
                className="max-w-[160px] rounded-md border border-code-border bg-code px-2 py-1.5 text-xs text-code-text focus:outline-none"
                aria-label="Filter by service"
              >
                <option value="all">All services</option>
                {services.map((service) => (
                  <option key={service} value={service}>
                    {service}
                  </option>
                ))}
              </select>
            )}

            <span className="ml-auto whitespace-nowrap font-mono text-[11px] text-code-muted">
              Matched: {filtered.length} / {lines.length} lines
            </span>
          </div>
        )}

        {invalidRegex && (
          <p className="border-b border-code-border bg-code-header px-4 py-1.5 text-[11px] text-danger">
            Invalid regular expression — check the pattern and try again.
          </p>
        )}

        <div
          ref={scrollRef}
          onScroll={handleScroll}
          className="relative flex-1 overflow-y-auto bg-code p-4 font-mono text-xs leading-relaxed"
        >
          {isLogsMode ? (
            filtered.length === 0 ? (
              <div className="text-code-muted">
                {chunks.length === 0 ? "Waiting for output..." : "No matching lines."}
              </div>
            ) : (
              filtered.map((line) => (
                <div
                  key={line.index}
                  className={`whitespace-pre-wrap break-all ${levelColorClass(line.level)}`}
                >
                  {isStackLogs && line.service ? (
                    <>
                      <span
                        className="font-semibold"
                        style={{ color: serviceColor(line.service) }}
                      >
                        {line.service}
                      </span>
                      <span className="text-code-muted"> | </span>
                      {renderHighlighted(line.message)}
                    </>
                  ) : (
                    renderHighlighted(line.message)
                  )}
                </div>
              ))
            )
          ) : chunks.length === 0 ? (
            <div className="text-code-muted">Waiting for output...</div>
          ) : (
            chunks.map((chunk, idx) => (
              <div
                key={idx}
                className={`whitespace-pre-wrap break-all ${getChunkColorClass(chunk)}`}
              >
                {chunk.text}
              </div>
            ))
          )}
        </div>

        {!autoScroll && isLogsMode && filtered.length > 0 && (
          <button
            type="button"
            onClick={() => {
              setAutoScroll(true);
              const element = scrollRef.current;
              if (element) element.scrollTop = element.scrollHeight;
            }}
            title="Jump to bottom"
            className="absolute bottom-4 right-4 inline-flex min-h-[34px] items-center gap-1.5 rounded-full border border-code-border bg-code-header px-3 py-1.5 text-xs font-medium text-code-text shadow-lg transition hover:bg-code cursor-pointer"
          >
            <ArrowDownToLine className="h-3.5 w-3.5" />
            Jump to bottom
          </button>
        )}
      </div>
    </div>
  );
}