import { useCallback, useEffect, useState } from "react";
import {
  X,
  History,
  GitBranch,
  GitCommitHorizontal,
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
  onClose: () => void;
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
      InProgress
    </span>
  );
}

export function DeploymentHistoryModal({ app, onClose }: DeploymentHistoryModalProps) {
  const [deployments, setDeployments] = useState<DeploymentSummary[]>([]);
  const [loadingList, setLoadingList] = useState(true);
  const [listError, setListError] = useState<string | null>(null);

  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [selectedDetail, setSelectedDetail] = useState<DeploymentDetail | null>(null);
  const [loadingDetail, setLoadingDetail] = useState(false);
  const [detailError, setDetailError] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  const loadList = useCallback(async () => {
    setLoadingList(true);
    setListError(null);
    try {
      const list = await deploymentsApi.listByApp(app.id);
      setDeployments(list);
    } catch (err) {
      setListError(err instanceof Error ? err.message : "Failed to load deployment history.");
    } finally {
      setLoadingList(false);
    }
  }, [app.id]);

  useEffect(() => {
    void loadList();
  }, [loadList]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") onClose();
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [onClose]);

  const handleSelectDeployment = async (id: string) => {
    setSelectedId(id);
    setLoadingDetail(true);
    setDetailError(null);
    setCopied(false);
    try {
      const detail = await deploymentsApi.getById(id);
      setSelectedDetail(detail);
    } catch (err) {
      setSelectedDetail(null);
      setDetailError(err instanceof Error ? err.message : "Failed to load deployment logs.");
    } finally {
      setLoadingDetail(false);
    }
  };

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
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4 backdrop-blur-xs"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div className="flex h-[82vh] w-full max-w-5xl flex-col overflow-hidden rounded-xl border border-slate-800 bg-slate-900 shadow-2xl">
        {/* Header */}
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-3.5">
          <div className="flex items-center gap-2.5 min-w-0">
            <div className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-indigo-500/15 text-indigo-400">
              <History className="h-4 w-4" />
            </div>
            <div className="min-w-0">
              <h2 className="truncate text-sm font-semibold text-slate-100">
                Deployment History — {app.name}
              </h2>
              <p className="truncate font-mono text-[11px] text-slate-400">
                {app.repoUrl} • {app.branch}
              </p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => void loadList()}
              disabled={loadingList}
              title="Refresh history"
              className="inline-flex items-center gap-1.5 rounded-md bg-slate-800 px-2.5 py-1.5 text-xs font-medium text-slate-300 transition hover:bg-slate-700 hover:text-white disabled:opacity-50 cursor-pointer"
            >
              <RefreshCw className={`h-3.5 w-3.5 ${loadingList ? "animate-spin" : ""}`} />
              Refresh
            </button>
            <button
              type="button"
              onClick={onClose}
              className="rounded-md p-1.5 text-slate-400 transition hover:bg-slate-800 hover:text-slate-100 cursor-pointer"
            >
              <X className="h-4 w-4" />
            </button>
          </div>
        </div>

        {/* Body */}
        <div className="flex flex-1 flex-col overflow-hidden md:flex-row">
          {/* Left pane: deployments list */}
          <div className="flex w-full shrink-0 flex-col border-b border-slate-800 md:w-[380px] md:border-b-0 md:border-r">
            <div className="border-b border-slate-800/80 bg-slate-900/80 px-4 py-2 text-[11px] font-semibold uppercase tracking-wider text-slate-400">
              Recent Builds ({deployments.length})
            </div>

            <div className="flex-1 overflow-y-auto p-2.5 space-y-2 max-h-64 md:max-h-none">
              {loadingList ? (
                <div className="flex items-center justify-center py-12 text-xs text-slate-400">
                  <Loader2 className="mr-2 h-4 w-4 animate-spin text-indigo-400" />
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
                  <History className="mb-2 h-8 w-8 text-slate-600" />
                  <p className="text-xs font-medium text-slate-300">No deployments yet</p>
                  <p className="mt-1 text-[11px] text-slate-500">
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
                      onClick={() => void handleSelectDeployment(d.id)}
                      className={`w-full rounded-lg border p-3 text-left transition cursor-pointer ${
                        isSelected
                          ? "border-indigo-500/60 bg-indigo-500/10 ring-1 ring-indigo-500/30"
                          : "border-slate-800 bg-slate-950/60 hover:border-slate-700 hover:bg-slate-800/50"
                      }`}
                    >
                      <div className="flex items-center justify-between gap-2">
                        <DeploymentStatusBadge status={d.status} />
                        <span className="inline-flex items-center gap-1 font-mono text-[11px] text-slate-400">
                          <Timer className="h-3 w-3 text-slate-500" />
                          {formatDuration(d.durationSeconds)}
                        </span>
                      </div>

                      <div className="mt-2 flex items-center gap-1.5 min-w-0">
                        {d.commitHash ? (
                          <span className="inline-flex shrink-0 items-center gap-1 rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[11px] font-medium text-amber-300 ring-1 ring-slate-700">
                            <GitCommitHorizontal className="h-3 w-3 text-amber-400" />
                            {d.commitHash}
                          </span>
                        ) : (
                          <span className="inline-flex shrink-0 items-center rounded bg-slate-800/80 px-1.5 py-0.5 font-mono text-[11px] text-slate-500">
                            no commit
                          </span>
                        )}
                        <span className="truncate text-xs text-slate-200" title={d.commitMessage ?? undefined}>
                          {d.commitMessage || "No commit message"}
                        </span>
                      </div>

                      <div className="mt-2 flex flex-wrap items-center justify-between gap-2 text-[11px] text-slate-500">
                        <span className="inline-flex items-center gap-1 rounded bg-slate-800/70 px-1.5 py-0.5 font-mono text-[10px] text-slate-300">
                          <GitBranch className="h-2.5 w-2.5 text-indigo-400" />
                          {d.branch}
                        </span>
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
          <div className="flex flex-1 flex-col overflow-hidden bg-slate-950">
            {!selectedId ? (
              <div className="flex flex-1 flex-col items-center justify-center p-8 text-center">
                <Terminal className="mb-3 h-9 w-9 text-slate-700" />
                <p className="text-sm font-medium text-slate-300">Select a deployment</p>
                <p className="mt-1 max-w-xs text-xs text-slate-500">
                  Click any build on the left to inspect its saved stdout/stderr build and startup logs.
                </p>
              </div>
            ) : loadingDetail ? (
              <div className="flex flex-1 items-center justify-center text-xs text-slate-400">
                <Loader2 className="mr-2 h-4 w-4 animate-spin text-indigo-400" />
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
                <div className="flex flex-wrap items-center justify-between gap-2 border-b border-slate-800 bg-slate-900/70 px-4 py-2.5">
                  <div className="flex flex-wrap items-center gap-2 min-w-0">
                    <DeploymentStatusBadge status={selectedDetail.status} />
                    {selectedDetail.commitHash && (
                      <span className="rounded bg-slate-800 px-1.5 py-0.5 font-mono text-[11px] text-amber-300">
                        {selectedDetail.commitHash}
                      </span>
                    )}
                    <span className="text-[11px] text-slate-400">
                      {new Date(selectedDetail.startedAt).toLocaleString()}
                    </span>
                    <span className="font-mono text-[11px] text-slate-500">
                      ({formatDuration(selectedDetail.durationSeconds)})
                    </span>
                  </div>

                  <button
                    type="button"
                    onClick={() => void handleCopyLogs()}
                    className={`inline-flex items-center gap-1.5 rounded-md px-2.5 py-1 text-xs font-medium transition cursor-pointer ${
                      copied
                        ? "bg-emerald-500/20 text-emerald-300"
                        : "bg-slate-800 text-slate-300 hover:bg-slate-700 hover:text-white"
                    }`}
                  >
                    {copied ? <Check className="h-3.5 w-3.5" /> : <Copy className="h-3.5 w-3.5" />}
                    {copied ? "Copied" : "Copy Log"}
                  </button>
                </div>

                <div className="flex-1 overflow-auto p-4 font-mono text-xs leading-relaxed text-slate-200">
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
