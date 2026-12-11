import { Check, Copy, Eye, EyeOff, Link2, Plus, Trash2 } from "lucide-react";
import type { ReactNode } from "react";
import { maskEnvText } from "./envUtils";
import type { UseEnvEditorReturn } from "./useEnvEditor";

interface EnvEditorProps {
  env: UseEnvEditorReturn;
  isServiceEdit: boolean;
  isCompose: boolean;
  isEdit: boolean;
  onToggleLink?: () => void;
  linkSuccess: string | null;
  linkPopover: ReactNode | null;
}

export function EnvEditor({
  env,
  isServiceEdit,
  isCompose,
  isEdit,
  onToggleLink,
  linkSuccess,
  linkPopover,
}: EnvEditorProps) {
  const {
    envVars,
    setEnvVars,
    envRows,
    envMode,
    rawRevealed,
    setRawRevealed,
    copiedRowId,
    envVarRows,
    allEnvRevealed,
    updateEnvRow,
    addEnvRow,
    removeEnvRow,
    setAllEnvRevealed,
    switchEnvMode,
    handleCopyEnvValue,
  } = env;

  return (
    <div>
      <div className="mb-1.5 flex flex-wrap items-center justify-between gap-2">
        <label className="block text-xs font-medium text-secondary">
          Environment Variables (`.env`)
        </label>
        <div className="flex flex-wrap items-center gap-1.5">
          <div className="flex items-center overflow-hidden rounded-md border border-strong bg-card text-[11px] font-medium">
            <button
              type="button"
              onClick={() => switchEnvMode("kv")}
              className={`px-2.5 py-1 transition cursor-pointer ${
                envMode === "kv" ? "bg-accent/20 text-accent-text" : "text-secondary hover:text-primary"
              }`}
            >
              Key-Value
            </button>
            <button
              type="button"
              onClick={() => switchEnvMode("raw")}
              className={`border-l border-strong px-2.5 py-1 transition cursor-pointer ${
                envMode === "raw" ? "bg-accent/20 text-accent-text" : "text-secondary hover:text-primary"
              }`}
            >
              Raw .env
            </button>
          </div>
          {envMode === "kv" && envVarRows.length > 0 && (
            <button
              type="button"
              onClick={() => setAllEnvRevealed(!allEnvRevealed)}
              title={allEnvRevealed ? "Mask all values" : "Reveal all values"}
              className="inline-flex min-w-[5.5rem] items-center justify-center gap-1 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-secondary transition hover:text-primary cursor-pointer"
            >
              {allEnvRevealed ? <EyeOff className="h-3.5 w-3.5" /> : <Eye className="h-3.5 w-3.5" />}
              {allEnvRevealed ? "Hide All" : "Show All"}
            </button>
          )}
          {!isServiceEdit && onToggleLink && (
            <button
              type="button"
              onClick={() => void onToggleLink()}
              className="inline-flex items-center gap-1 rounded-md border border-accent/40 bg-accent/10 px-2.5 py-1 text-[11px] font-medium text-accent-text transition hover:bg-accent-hover/20 cursor-pointer"
            >
              <Link2 className="h-3 w-3" />
              + Link Service
            </button>
          )}
        </div>
      </div>

      {linkSuccess && (
        <div className="mb-2 flex items-center gap-1.5 rounded-lg border border-success/30 bg-success/10 px-3 py-1.5 text-xs text-success">
          <Check className="h-3.5 w-3.5 shrink-0" />
          <span>{linkSuccess}</span>
        </div>
      )}

      {linkPopover}

      {envMode === "kv" ? (
        <div className="space-y-1.5">
          {envRows.length === 0 ? (
            <p className="rounded-lg border border-dashed border-strong px-3 py-3 text-center text-[11px] text-muted">
              No environment variables yet — add one or link a managed service.
            </p>
          ) : (
            envRows.map((row) =>
              row.isVar ? (
                <div key={row.id} className="flex flex-wrap items-center gap-1.5">
                  <input
                    type="text"
                    autoComplete="off"
                    data-1p-ignore="true"
                    data-lpignore="true"
                    value={row.key}
                    onChange={(e) => updateEnvRow(row.id, { key: e.target.value })}
                    placeholder="KEY"
                    aria-label="Variable name"
                    className="w-full rounded-md border border-strong bg-input px-2 py-1.5 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none sm:w-44 sm:shrink-0"
                  />
                  <input
                    type={row.revealed ? "text" : "password"}
                    autoComplete="off"
                    data-1p-ignore="true"
                    data-lpignore="true"
                    value={row.value}
                    onChange={(e) => updateEnvRow(row.id, { value: e.target.value })}
                    placeholder="value"
                    aria-label="Variable value"
                    className="min-w-0 flex-1 rounded-md border border-strong bg-input px-2 py-1.5 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                  />
                  <div className="flex shrink-0 items-center gap-0.5 w-20 justify-end">
                    <button
                      type="button"
                      onClick={() => updateEnvRow(row.id, { revealed: !row.revealed })}
                      title={row.revealed ? "Hide value" : "Show value"}
                      aria-label={row.revealed ? "Hide value" : "Show value"}
                      className="inline-flex h-6 w-6 items-center justify-center rounded text-secondary transition hover:bg-elevated hover:text-primary cursor-pointer"
                    >
                      {row.revealed ? <EyeOff className="h-3.5 w-3.5" /> : <Eye className="h-3.5 w-3.5" />}
                    </button>
                    <button
                      type="button"
                      onClick={() => void handleCopyEnvValue(row)}
                      title={copiedRowId === row.id ? "Copied" : "Copy value"}
                      aria-label="Copy value"
                      className={`inline-flex h-6 w-6 items-center justify-center rounded transition hover:bg-elevated cursor-pointer ${
                        copiedRowId === row.id ? "text-success" : "text-secondary hover:text-primary"
                      }`}
                    >
                      {copiedRowId === row.id ? (
                        <Check className="h-3.5 w-3.5" />
                      ) : (
                        <Copy className="h-3.5 w-3.5" />
                      )}
                    </button>
                    <button
                      type="button"
                      onClick={() => removeEnvRow(row.id)}
                      title="Remove variable"
                      aria-label="Remove variable"
                      className="inline-flex h-6 w-6 items-center justify-center rounded text-secondary transition hover:bg-danger/20 hover:text-danger cursor-pointer"
                    >
                      <Trash2 className="h-3.5 w-3.5" />
                    </button>
                  </div>
                </div>
              ) : (
                <div key={row.id} className="flex flex-wrap items-center gap-1.5">
                  <input
                    type="text"
                    autoComplete="off"
                    value={row.line}
                    onChange={(e) => updateEnvRow(row.id, { line: e.target.value })}
                    placeholder="# comment or blank line"
                    aria-label="Comment line"
                    className="w-full min-w-0 flex-1 rounded-md border border-strong bg-input px-2 py-1.5 font-mono text-xs italic text-muted placeholder-muted focus:border-accent focus:outline-none"
                  />
                  <button
                    type="button"
                    onClick={() => removeEnvRow(row.id)}
                    title="Remove line"
                    aria-label="Remove line"
                    className="inline-flex h-6 w-6 items-center justify-center rounded text-secondary transition hover:bg-danger/20 hover:text-danger cursor-pointer"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </div>
              )
            )
          )}
          <button
            type="button"
            onClick={addEnvRow}
            className="inline-flex items-center gap-1.5 rounded-md border border-dashed border-strong px-2.5 py-1.5 text-[11px] font-medium text-secondary transition hover:border-accent hover:text-accent-text cursor-pointer"
          >
            <Plus className="h-3.5 w-3.5" />
            Add Variable
          </button>
        </div>
      ) : rawRevealed ? (
        <div className="space-y-1">
          <textarea
            rows={6}
            name="app_env_vars"
            autoComplete="off"
            data-1p-ignore="true"
            data-lpignore="true"
            value={envVars}
            onChange={(e) => setEnvVars(e.target.value)}
            placeholder={
              "ASPNETCORE_ENVIRONMENT=Production\nConnectionStrings__Default=Host=pg-main;Port=5432;..."
            }
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
          />
          <p className="flex items-center gap-1 text-[11px] text-muted">
            <EyeOff className="h-3 w-3 shrink-0" />
            Values are visible while editing raw .env. Switching back to Key-Value re-masks them.
          </p>
        </div>
      ) : (
        <div className="space-y-1.5">
          <textarea
            rows={6}
            readOnly
            autoComplete="off"
            value={maskEnvText(envVars)}
            placeholder="Values are masked while raw mode is read-only."
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:outline-none"
          />
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="text-[11px] text-muted">Raw mode is read-only while values are masked.</p>
            <button
              type="button"
              onClick={() => setRawRevealed(true)}
              className="inline-flex items-center gap-1.5 rounded-md border border-accent/40 bg-accent/10 px-2.5 py-1 text-[11px] font-medium text-accent-text transition hover:bg-accent-hover/20 cursor-pointer"
            >
              <Eye className="h-3.5 w-3.5" />
              Reveal &amp; Edit Raw
            </button>
          </div>
        </div>
      )}
      <p className="mt-1 text-[11px] text-muted">
        Encrypted at rest in the database and written to the VM as <span className="font-mono">.env</span>{" "}
        (chmod 600).
      </p>
      {envMode === "kv" && (
        <p className="mt-1 text-[11px] text-muted">
          Values are masked by default — Copy and Save &amp; Apply always use the real values.
        </p>
      )}
      {isCompose && (
        <p className="mt-1 text-[11px] text-muted">
          Use <code>{"${VAR}"}</code> to interpolate values in your YAML or add{" "}
          <code>env_file: .env</code> to a service to pass them to its container.
        </p>
      )}
      {isEdit && (
        <p className="mt-1 text-[11px] text-muted">
          {isCompose
            ? "Save & Apply queues a Compose deploy with the updated settings and .env."
            : "Changes to ports or environment variables require container recreation. Use Save & Apply to apply immediately without rebuilding."}
        </p>
      )}
    </div>
  );
}