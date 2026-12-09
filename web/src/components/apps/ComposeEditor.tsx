import { AlertTriangle, FileCode, RotateCcw } from "lucide-react";

interface ComposeEditorProps {
  composeContent: string;
  composeDirty: boolean;
  composeValidationError: string | null;
  busy: boolean;
  isEdit: boolean;
  isServiceEdit: boolean;
  isCatalog: boolean;
  onChange: (value: string) => void;
  onReset: () => void;
}

export function ComposeEditor({
  composeContent,
  composeDirty,
  composeValidationError,
  busy,
  isEdit,
  isServiceEdit,
  isCatalog,
  onChange,
  onReset,
}: ComposeEditorProps) {
  return (
    <div id="compose-panel" role="tabpanel" aria-labelledby="compose-tab" className="space-y-2">
      <div className="flex items-center justify-between gap-2">
        <label className="flex items-center gap-1.5 text-xs font-medium text-secondary">
          <FileCode className="h-3.5 w-3.5 text-accent-text" />
          docker-compose.yml
        </label>
        <div className="flex items-center gap-2">
          {composeDirty && (
            <span className="inline-flex items-center gap-1 text-[11px] font-medium text-warning">
              <span className="h-1.5 w-1.5 rounded-full bg-warning" />
              Unsaved changes
            </span>
          )}
          <button
            type="button"
            disabled={!composeDirty || busy}
            onClick={onReset}
            title="Revert unsaved edits to the server version"
            className="inline-flex items-center gap-1.5 rounded-md border border-strong bg-card px-2 py-1 text-[11px] font-medium text-secondary transition hover:text-primary disabled:cursor-not-allowed disabled:opacity-50 cursor-pointer"
          >
            <RotateCcw className="h-3 w-3" />
            Reset
          </button>
        </div>
      </div>
      <textarea
        rows={18}
        spellCheck={false}
        value={composeContent}
        onChange={(e) => onChange(e.target.value)}
        onKeyDown={(e) => {
          if (e.key !== "Tab" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey) return;
          e.preventDefault();
          const editor = e.currentTarget;
          const { selectionStart, selectionEnd } = editor;
          onChange(editor.value.slice(0, selectionStart) + "  " + editor.value.slice(selectionEnd));
          requestAnimationFrame(() => editor.setSelectionRange(selectionStart + 2, selectionStart + 2));
        }}
        placeholder={"services:\n  web:\n    image: nginx:alpine"}
        className="w-full resize-y rounded-lg border border-code-border bg-code px-3 py-2 font-mono text-xs text-code-text placeholder-muted focus:border-accent focus:outline-none"
      />
      {isEdit && composeValidationError ? (
        <p
          role="alert"
          className="flex items-start gap-1.5 rounded-lg border border-danger/40 bg-danger/10 px-3 py-2 text-xs text-danger"
        >
          <AlertTriangle className="h-3.5 w-3.5 mt-px shrink-0" />
          {composeValidationError}
        </p>
      ) : (
        <p className="text-[11px] text-muted">
          {isServiceEdit
            ? "Save & Apply re-creates the service with the updated Compose file and preserves its Sindri network and labels."
            : isCatalog
            ? "Sindri restores its managed routing, labels, and networks around your edits, so you can change images, ports, and volumes safely."
            : "Use the Compose file to change images, ports, and volumes. Save & Apply applies changes without rebuilding images."}
        </p>
      )}
    </div>
  );
}