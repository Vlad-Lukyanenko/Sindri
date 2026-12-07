import { useEffect, useRef, useState } from "react";
import { Terminal, Trash2, X, ArrowDownToLine } from "lucide-react";
import { terminalHub, type StreamHandle } from "../terminalHub";
import type { TerminalChunk, TerminalSession } from "../types";

interface TerminalDrawerProps {
  session: TerminalSession;
  onClose: () => void;
  onDockerInstalled: (serverId: string) => void;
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
    return "text-red-400";
  }

  if (chunk.stream === "system") {
    return "text-sky-400";
  }

  if (chunk.stream === "stderr") {
    return "text-slate-300";
  }

  return "text-slate-200";
}

export function TerminalDrawer({
  session,
  onClose,
  onDockerInstalled,
  onServiceDeployed,
  onAppDeployed,
}: TerminalDrawerProps) {
  const [chunks, setChunks] = useState<TerminalChunk[]>([]);
  const [streaming, setStreaming] = useState(true);
  const [autoScroll, setAutoScroll] = useState(true);
  const bottomRef = useRef<HTMLDivElement | null>(null);
  const handleRef = useRef<StreamHandle | null>(null);

  useEffect(() => {
    setChunks([]);
    setStreaming(true);

    let cancelled = false;

    const callbacks = {
      onChunk: (chunk: TerminalChunk) => {
        if (cancelled) return;
        setChunks((prev) => [...prev, chunk]);
        if (chunk.isCompleted) {
          setStreaming(false);
        }
        if (chunk.dockerInstalled) {
          onDockerInstalled(session.serverId);
        }
        if (chunk.serviceDeployed) {
          onServiceDeployed(session.serverId);
        }
        if (chunk.appDeployed !== undefined && chunk.appDeployed !== null) {
          onAppDeployed(session.serverId);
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

    const start = async () => {
      const handle =
        session.mode === "install-docker"
          ? await terminalHub.streamDockerInstall(session.serverId, callbacks)
          : session.mode === "deploy-service"
          ? await terminalHub.streamDeployService(
              session.serverId,
              session.serviceType,
              session.instanceName,
              session.parameters,
              callbacks
            )
          : session.mode === "deploy-app"
          ? await terminalHub.streamDeployApp(
              session.serverId,
              session.appId,
              callbacks
            )
          : session.mode === "rollback-app"
          ? await terminalHub.streamRollbackApp(
              session.serverId,
              session.appId,
              callbacks
            )
          : await terminalHub.streamContainerLogs(
              session.serverId,
              session.containerId,
              100,
              callbacks
            );

      if (cancelled) {
        await handle.stop();
      } else {
        handleRef.current = handle;
      }
    };

    void start();

    return () => {
      cancelled = true;
      const handle = handleRef.current;
      handleRef.current = null;
      if (handle) {
        void handle.stop();
      }
    };
  }, [session, onDockerInstalled, onServiceDeployed, onAppDeployed]);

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
    <div className="fixed inset-0 z-50 flex items-end justify-center bg-black/60 backdrop-blur-xs sm:items-center sm:p-6">
      <div className="flex h-[75vh] w-full max-w-5xl flex-col overflow-hidden rounded-t-xl border border-slate-700 bg-slate-950 shadow-2xl sm:rounded-xl">
        <div className="flex items-center justify-between border-b border-slate-800 bg-slate-900 px-4 py-3">
          <div className="flex min-w-0 items-center gap-2.5">
            <Terminal className="h-4 w-4 shrink-0 text-indigo-400" />
            <div className="min-w-0">
              <div className="flex items-center gap-2">
                <h3 className="truncate text-sm font-semibold text-slate-100">
                  {session.title}
                </h3>
                {streaming ? (
                  <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2 py-0.5 text-[10px] font-medium text-emerald-400">
                    <span className="h-1.5 w-1.5 animate-pulse rounded-full bg-emerald-400" />
                    Live
                  </span>
                ) : (
                  <span className="rounded-full bg-slate-800 px-2 py-0.5 text-[10px] font-medium text-slate-400">
                    Ended
                  </span>
                )}
              </div>
              <p className="truncate font-mono text-[11px] text-slate-400">
                {session.subtitle}
              </p>
            </div>
          </div>

          <div className="flex items-center gap-1.5">
            <button
              onClick={() => setAutoScroll((v) => !v)}
              title="Toggle auto-scroll"
              className={`inline-flex items-center gap-1 rounded-md px-2.5 py-1.5 text-xs font-medium transition cursor-pointer ${
                autoScroll
                  ? "bg-indigo-500/20 text-indigo-300 ring-1 ring-indigo-500/40"
                  : "bg-slate-800 text-slate-400 hover:text-slate-200"
              }`}
            >
              <ArrowDownToLine className="h-3.5 w-3.5" />
              Auto-scroll
            </button>

            <button
              onClick={() => setChunks([])}
              title="Clear console"
              className="inline-flex items-center gap-1 rounded-md bg-slate-800 px-2.5 py-1.5 text-xs font-medium text-slate-300 hover:bg-slate-700 cursor-pointer"
            >
              <Trash2 className="h-3.5 w-3.5" />
              Clear
            </button>

            <button
              onClick={handleClose}
              title="Close terminal"
              className="inline-flex items-center gap-1 rounded-md bg-slate-800 px-2.5 py-1.5 text-xs font-medium text-slate-300 hover:bg-rose-500/20 hover:text-rose-300 cursor-pointer"
            >
              <X className="h-3.5 w-3.5" />
              Close
            </button>
          </div>
        </div>

        <div className="flex-1 overflow-y-auto bg-[#070b14] p-4 font-mono text-xs leading-relaxed">
          {chunks.length === 0 ? (
            <div className="text-slate-500">Waiting for output...</div>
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
