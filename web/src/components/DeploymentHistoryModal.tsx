import { useEffect, useRef, useState } from "react";
import {
  X,
  History,
  GitBranch,
  GitCommitHorizontal,
  Layers,
  Clock,
  Timer,
  Copy,
  Check,
  Loader2,
  RefreshCw,
  Terminal,
  AlertCircle,
} from "lucide-react";
import { deploymentsApi } from "../api";
import type { DeploymentDetail, DeploymentSummary, WebApp } from "../types";

interface DeploymentHistoryModalProps {
  app: WebApp;
  initialDeploymentId?: string;
  onClose: () => void;
}

function isActive(status: string) {
  return status === "Queued" || status === "InProgress";
}

function formatDuration(seconds: number | null): string {
  if (seconds === null || seconds === undefined) return "In progress";
  if (seconds < 60) return `${seconds}s`;
  const mins = Math.floor(seconds / 60);
  const rem = seconds % 60;
  return rem === 0 ? `${mins}m` : `${mins}m ${rem}s`;
}

function DeploymentStatusBadge({ status }: { status: string }) {
  const s = status.toLowerCase();
  if (s === "success") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-500/15 px-2 py-0.5 text-[11px] font-medium text-emerald-400 ring-1 ring-emerald-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-emerald-400" />
        Success
      </span>
    );
  }
  if (s === "failed") {
    return (
      <span className="inline-flex items-center gap-1.5 rounded-full bg-rose-500/15 px-2 py-0.5 text-[11px] font-medium text-rose-400 ring-1 ring-rose-500/30">
        <span className="h-1.5 w-1.5 rounded-full bg-rose-400" />
        Failed
      </span>
    );
  }
  return (
    <span className="inline-flex items-center gap-1.5 rounded-full bg-sky-500/15 px-2 py-0.5 text-[11px] font-medium text-sky-400 ring-1 ring-sky-500/30">
      <Loader2 className="h-3 w-3 animate-spin" />
      {s === "queued" ? "Queued" : "In progress"}
    </span>
  );
}

export function DeploymentHistoryModal({ app, initialDeploymentId, onClose }: DeploymentHistoryModalProps) {
  const isInlineCompose = app.deploymentMode === "InlineCompose";
  const [deployments, setDeployments] = useState<DeploymentSummary[]>([]);
  const [loadingList, setLoadingList] = useState(true);
  const [listError, setListError] = useState<string | null>(null);

  const [chosenId, setChosenId] = useState<string | undefined>(initialDeploymentId);
  const [selectedDetail, setSelectedDetail] = useState<DeploymentDetail | null>(null);
  const [detailError, setDetailError] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const logRef = useRef<HTMLDivElement>(null);
  const followLog = useRef(true);
  const selectedId = chosenId ?? deployments[0]?.id;

  useEffect(() => {
    const controller = new AbortController();
    let timer: number | undefined;
    setLoadingList(true);
    const loadList = async () => {
      try {
        const list = await deploymentsApi.listByApp(app.id, controller.signal);
        if (controller.signal.aborted) return;
        setDeployments(list);
        setListError(null);
        if (list.some((item) => isActive(item.status))) {
          timer = window.setTimeout(loadList, 1500);
        }
      } catch (err) {
        if (controller.signal.aborted) return;
        setListError(err instanceof Error ? err.message : "Failed to load deployment history.");
        timer = window.setTimeout(loadList, 3000);
      } finally {
        if (!controller.signal.aborted) setLoadingList(false);
      }
    };

    void loadList();
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [app.id, refresh]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") onClose();
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [onClose]);

  useEffect(() => {
    if (!selectedId) return;
    const controller = new AbortController();
    let timer: number | undefined;
    setSelectedDetail(null);
    setDetailError(null);
    setCopied(false);
    followLog.current = true;

    const loadDetail = async () => {
      try {
        const detail = await deploymentsApi.getById(selectedId, controller.signal);
        if (controller.signal.aborted) return;
        setSelectedDetail(detail);
        setDetailError(null);
        if (isActive(detail.status)) {
          timer = window.setTimeout(loadDetail, 1500);
        }
      } catch (err) {
        if (controller.signal.aborted) return;
        setDetailError(err instanceof Error ? err.message : "Failed to load deployment logs.");
        timer = window.setTimeout(loadDetail, 3000);
      }
    };

    void loadDetail();
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [selectedId, refresh]);

  useEffect(() => {
    if (followLog.current && logRef.current) {
      logRef.current.scrollTop = logRef.current.scrollHeight;
    }
  }, [selectedDetail?.logs]);

  const handleCopyLogs = async () => {
    if (!selectedDetail) return;
    try {
      await navigator.clipboard.writeText(selectedDetail.logs || "");
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1800);
    } catch {
      // ignore clipboard errors
    }
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-[var(--overlay-backdrop)] p-3 sm:p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div className="flex h-[85dvh] max-h-[90dvh] w-[calc(100%-1.5rem)] max-w-5xl flex-col overflow-hidden rounded-xl border border-subtle bg-card shadow-2xl">
        {/* Header */}
        <div className="flex items-center justify-between border-b border-subtle px-5 py-3.5">
          <div className="flex items-center gap-2.5 min-w-0">
            <div className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-accent/15 text-accent-text">
              <History className="h-4 w-4" />
            </div>
            <div className="min-w-0">
              <h2 className="truncate text-sm font-semibold text-primary">
                Deployment History — {app.name}
              </h2>
              <p className="truncate font-mono text-[11px] text-secondary">
                {isInlineCompose ? "Docker Compose · Pasted YAML" : `${app.repoUrl} • ${app.branch}`}
              </p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => setRefresh((value) => value + 1)}
              disabled={loadingList}
              title="Refresh history"
              className="inline-flex items-center gap-1.5 rounded-md bg-elevated px-2.5 py-1.5 text-xs font-medium text-secondary transition hover:bg-card-hover hover:text-primary disabled:opacity-50 cursor-pointer"
            >
              <RefreshCw className={`h-3.5 w-3.5 ${loadingList ? "animate-spin" : ""}`} />
              Refresh
            </button>
            <button
              type="button"
              onClick={onClose}
              className="rounded-md p-1.5 text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
            >
              <X className="h-4 w-4" />
            </button>
          </div>
        </div>

        {/* Body */}
        <div className="flex flex-1 flex-col overflow-hidden md:flex-row">
          {/* Left pane: deployments list */}
          <div className="flex w-full shrink-0 flex-col border-b border-subtle md:w-[380px] md:border-b-0 md:border-r">
            <div className="border-b border-subtle/80 bg-card/80 px-4 py-2 text-[11px] font-semibold uppercase tracking-wider text-secondary">
              Recent Builds ({deployments.length})
            </div>

            <div className="flex-1 overflow-y-auto p-2.5 space-y-2 max-h-64 md:max-h-none">
              {loadingList ? (
                <div className="flex items-center justify-center py-12 text-xs text-secondary">
                  <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" />
                  Loading deployments...
                </div>
              ) : listError ? (
                <div className="rounded-lg border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300">
                  <div className="flex items-center gap-1.5 font-medium">
                    <AlertCircle className="h-3.5 w-3.5 shrink-0" />
                    {listError}
                  </div>
                </div>
              ) : deployments.length === 0 ? (
                <div className="flex flex-col items-center justify-center py-12 text-center px-4">
                  <History className="mb-2 h-8 w-8 text-muted" />
                  <p className="text-xs font-medium text-secondary">No deployments yet</p>
                  <p className="mt-1 text-[11px] text-muted">
                    Deploy or redeploy this application to record build logs and commit metadata.
                  </p>
                </div>
              ) : (
                deployments.map((d) => {
                  const isSelected = selectedId === d.id;
                  return (
                    <button
                      key={d.id}
                      type="button"
                          onClick={() => setChosenId(d.id)}
                      className={`w-full rounded-lg border p-3 text-left transition cursor-pointer ${
                        isSelected
                          ? "border-accent/60 bg-accent/10 ring-1 ring-accent/30"
                          : "border-subtle bg-app/60 hover:border-strong hover:bg-elevated/50"
                      }`}
                    >
                      <div className="flex items-center justify-between gap-2">
                        <DeploymentStatusBadge status={d.status} />
                        <span className="inline-flex items-center gap-1 font-mono text-[11px] text-secondary">
                          <Timer className="h-3 w-3 text-muted" />
                          {d.status === "Queued" ? "Waiting" : formatDuration(d.durationSeconds)}
                        </span>
                      </div>

                      <div className="mt-2 flex items-center gap-1.5 min-w-0">
                        {isInlineCompose ? (
                          <span className="inline-flex shrink-0 items-center gap-1 rounded bg-elevated px-1.5 py-0.5 text-[11px] text-secondary">
                            <Layers className="h-3 w-3 text-accent-text" />
                            Compose
                          </span>
                        ) : d.commitHash ? (
                          <span className="inline-flex shrink-0 items-center gap-1 rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] font-medium text-amber-300 ring-1 ring-strong">
                            <GitCommitHorizontal className="h-3 w-3 text-amber-400" />
                            {d.commitHash}
                          </span>
                        ) : (
                          <span className="inline-flex shrink-0 items-center rounded bg-elevated/80 px-1.5 py-0.5 font-mono text-[11px] text-muted">
                            no commit
                          </span>
                        )}
                        {!isInlineCompose && (
                          <span className="truncate text-xs text-primary" title={d.commitMessage ?? undefined}>
                            {d.commitMessage || "No commit message"}
                          </span>
                        )}
                      </div>

                      <div className="mt-2 flex flex-wrap items-center justify-between gap-2 text-[11px] text-muted">
                        {d.branch && (
                          <span className="inline-flex items-center gap-1 rounded bg-elevated/70 px-1.5 py-0.5 font-mono text-[10px] text-secondary">
                            <GitBranch className="h-2.5 w-2.5 text-accent-text" />
                            {d.branch}
                          </span>
                        )}
                        <span className="inline-flex items-center gap-1">
                          <Clock className="h-3 w-3" />
                          {new Date(d.startedAt).toLocaleString()}
                        </span>
                      </div>
                    </button>
                  );
                })
              )}
            </div>
          </div>

          {/* Right pane: log viewer */}
          <div className="flex flex-1 flex-col overflow-hidden bg-app">
            {!selectedId ? (
              <div className="flex flex-1 flex-col items-center justify-center p-8 text-center">
                <Terminal className="mb-3 h-9 w-9 text-muted" />
                <p className="text-sm font-medium text-secondary">Select a deployment</p>
                <p className="mt-1 max-w-xs text-xs text-muted">
                  Click any build on the left to inspect its saved stdout/stderr build and startup logs.
                </p>
              </div>
            ) : !detailError && selectedDetail?.id !== selectedId ? (
              <div className="flex flex-1 items-center justify-center text-xs text-secondary">
                <Loader2 className="mr-2 h-4 w-4 animate-spin text-accent-text" />
                Loading build logs...
              </div>
            ) : detailError ? (
              <div className="flex flex-1 items-center justify-center p-6">
                <div className="rounded-lg border border-rose-500/30 bg-rose-500/10 px-4 py-3 text-xs text-rose-300">
                  {detailError}
                </div>
              </div>
            ) : selectedDetail ? (
              <>
                <div className="flex flex-wrap items-center justify-between gap-2 border-b border-subtle bg-card/70 px-4 py-2.5">
                  <div className="flex flex-wrap items-center gap-2 min-w-0">
                    <DeploymentStatusBadge status={selectedDetail.status} />
                    {selectedDetail.commitHash && (
                      <span className="rounded bg-elevated px-1.5 py-0.5 font-mono text-[11px] text-amber-300">
                        {selectedDetail.commitHash}
                      </span>
                    )}
                    <span className="text-[11px] text-secondary">
                      {new Date(selectedDetail.startedAt).toLocaleString()}
                    </span>
                    <span className="font-mono text-[11px] text-muted">
                      ({selectedDetail.status === "Queued" ? "Waiting" : formatDuration(selectedDetail.durationSeconds)})
                    </span>
                  </div>

                  <button
                    type="button"
                    onClick={() => void handleCopyLogs()}
                    className={`inline-flex items-center gap-1.5 rounded-md px-2.5 py-1 text-xs font-medium transition cursor-pointer ${
                      copied
                        ? "bg-emerald-500/20 text-emerald-300"
                        : "bg-elevated text-secondary hover:bg-card-hover hover:text-primary"
                    }`}
                  >
                    {copied ? <Check className="h-3.5 w-3.5" /> : <Copy className="h-3.5 w-3.5" />}
                    {copied ? "Copied" : "Copy Log"}
                  </button>
                </div>

                <div
                  ref={logRef}
                  onScroll={(event) => {
                    const log = event.currentTarget;
                    followLog.current = log.scrollHeight - log.scrollTop - log.clientHeight < 24;
                  }}
                  className="terminal-surface flex-1 overflow-auto bg-[#070b14] p-4 font-mono text-xs leading-relaxed text-slate-200"
                >
                  {selectedDetail.logs ? (
                    <pre className="whitespace-pre-wrap break-words">{selectedDetail.logs}</pre>
                  ) : (
                    <span className="text-slate-500 italic">No log output recorded for this deployment.</span>
                  )}
                </div>
              </>
            ) : null}
          </div>
        </div>
      </div>
    </div>
  );
}
