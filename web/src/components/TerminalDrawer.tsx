import { useEffect, useRef, useState } from "react";
import { Terminal, Trash2, X, ArrowDownToLine } from "lucide-react";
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

const ERROR_PATTERN = /error|failed|fatal|denied|cannot|exception/i;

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
    case "deploy-service":
      return `deploy-service:${session.serverId}:${session.serviceType}:${session.instanceName}`;
    case "rollback-app":
      return `rollback-app:${session.serverId}:${session.appId}`;
  }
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
  const bottomRef = useRef<HTMLDivElement | null>(null);
  const handleRef = useRef<StreamHandle | null>(null);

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

  useEffect(() => {
    const activeSession = sessionRef.current;
    setChunks([]);
    setStreaming(true);

    let cancelled = false;

    const callbacks = {
      onChunk: (chunk: TerminalChunk) => {
        if (cancelled) return;
        setChunks((prev) => [...prev, chunk]);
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
      bottomRef.current?.scrollIntoView({ behavior: "instant" });
    }
  }, [chunks, autoScroll]);

  const handleClose = () => {
    const handle = handleRef.current;
    handleRef.current = null;
    if (handle) {
      void handle.stop();
    }
    onClose();
  };

  return (
    <div className="fixed inset-0 z-50 flex items-end justify-center bg-[var(--overlay-backdrop)] backdrop-blur-xs sm:items-center sm:p-6">
      <div className="terminal-surface flex h-[85dvh] sm:h-[75dvh] max-h-[90dvh] w-full max-w-5xl flex-col overflow-hidden rounded-t-xl border border-code-border bg-code pb-[env(safe-area-inset-bottom)] shadow-2xl sm:rounded-xl sm:pb-0">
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

        <div className="flex-1 overflow-y-auto bg-code p-4 font-mono text-xs leading-relaxed">
          {chunks.length === 0 ? (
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
          <div ref={bottomRef} />
        </div>
      </div>
    </div>
  );
}
