import { Database, Link2, Loader2, X } from "lucide-react";
import type { UseServiceLinkReturn } from "./useServiceLink";

export function ServiceLinkPanel({
  link,
  onClose,
}: {
  link: UseServiceLinkReturn;
  onClose: () => void;
}) {
  const {
    linkLoading,
    linkPresets,
    linkError,
    selectedLinkService,
    selectedLinkServiceId,
    selectLinkService,
    selectedPresetId,
    setSelectedPresetId,
    linkDbName,
    setLinkDbName,
    linkCreateDb,
    setLinkCreateDb,
    linkRedisDbIndex,
    setLinkRedisDbIndex,
    linking,
    handleLinkService,
  } = link;

  return (
    <div className="mb-3 rounded-xl border border-accent/30 bg-app/90 p-3.5 shadow-lg space-y-3">
      <div className="flex items-center justify-between">
        <div className="flex items-center gap-1.5 text-xs font-semibold text-primary">
          <Database className="h-3.5 w-3.5 text-accent-text" />
          Link Managed Service
        </div>
        <button
          type="button"
          onClick={onClose}
          className="rounded p-0.5 text-secondary hover:bg-elevated hover:text-primary cursor-pointer"
        >
          <X className="h-3.5 w-3.5" />
        </button>
      </div>

      {linkLoading ? (
        <div className="flex items-center gap-2 py-4 text-xs text-secondary">
          <Loader2 className="h-3.5 w-3.5 animate-spin text-accent-text" />
          Loading deployed services...
        </div>
      ) : linkPresets.length === 0 ? (
        <p className="py-2 text-xs text-secondary">
          No managed services deployed on this server yet. Deploy a database or cache from the
          1-Click Service Catalog first.
        </p>
      ) : (
        <>
          {linkError && (
            <div className="rounded-lg border border-rose-500/40 bg-rose-500/10 px-2.5 py-1.5 text-xs text-rose-300">
              {linkError}
            </div>
          )}

          <div>
            <label className="mb-1 block text-[11px] font-medium text-secondary">
              Service Instance
            </label>
            <select
              value={selectedLinkServiceId}
              onChange={(e) => {
                const found = linkPresets.find((s) => s.serviceId === e.target.value);
                if (found) selectLinkService(found);
              }}
              className="w-full rounded-lg border border-strong bg-card px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
            >
              {linkPresets.map((svc) => (
                <option key={svc.serviceId} value={svc.serviceId}>
                  {svc.instanceName} ({svc.serviceName})
                </option>
              ))}
            </select>
          </div>

          {selectedLinkService && (
            <>
              {selectedLinkService.presets.length > 0 && (
                <div>
                  <label className="mb-1 block text-[11px] font-medium text-secondary">
                    Format Preset
                  </label>
                  <div className="flex flex-wrap gap-1.5">
                    {selectedLinkService.presets.map((preset) => (
                      <button
                        key={preset.id}
                        type="button"
                        onClick={() => setSelectedPresetId(preset.id)}
                        className={`rounded-md border px-2.5 py-1 text-[11px] font-medium transition cursor-pointer ${
                          selectedPresetId === preset.id
                            ? "border-accent bg-accent/20 text-indigo-200"
                            : "border-strong bg-card text-secondary hover:border-strong"
                        }`}
                      >
                        {preset.label}
                      </button>
                    ))}
                  </div>
                </div>
              )}

              {selectedLinkService.supportsCustomDatabase && (
                <div className="space-y-2">
                  <div>
                    <label className="mb-1 block text-[11px] font-medium text-secondary">
                      Database Name
                    </label>
                    <input
                      type="text"
                      value={linkDbName}
                      onChange={(e) => setLinkDbName(e.target.value)}
                      placeholder={selectedLinkService.defaultDatabaseName ?? "app_db"}
                      className="w-full rounded-lg border border-strong bg-card px-2.5 py-1.5 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
                    />
                  </div>

                  {selectedLinkService.autoCreatesDatabase ? (
                    <label className="inline-flex items-center gap-2 text-[11px] text-secondary cursor-pointer">
                      <input
                        type="checkbox"
                        checked={linkCreateDb}
                        onChange={(e) => setLinkCreateDb(e.target.checked)}
                        className="rounded border-strong bg-card"
                      />
                      Auto-create database on {selectedLinkService.instanceName} if it does not exist
                    </label>
                  ) : (
                    <p className="text-[11px] text-muted">
                      This database is created automatically on first write.
                    </p>
                  )}
                </div>
              )}

              {selectedLinkService.supportsRedisDbIndex && (
                <div>
                  <label className="mb-1 block text-[11px] font-medium text-secondary">
                    Redis DB Index (0–15)
                  </label>
                  <input
                    type="number"
                    min={0}
                    max={15}
                    value={linkRedisDbIndex}
                    onChange={(e) => setLinkRedisDbIndex(e.target.value)}
                    className="w-28 rounded-lg border border-strong bg-card px-2.5 py-1.5 font-mono text-xs text-primary focus:border-accent focus:outline-none"
                  />
                </div>
              )}

              <div className="flex items-center justify-end gap-2 pt-1">
                <button
                  type="button"
                  onClick={onClose}
                  className="rounded-md border border-strong px-2.5 py-1 text-[11px] font-medium text-secondary hover:bg-elevated cursor-pointer"
                >
                  Cancel
                </button>
                <button
                  type="button"
                  disabled={linking}
                  onClick={() => void handleLinkService()}
                  className="inline-flex items-center gap-1.5 rounded-md bg-accent px-3 py-1 text-[11px] font-medium text-white hover:bg-accent-hover disabled:opacity-50 cursor-pointer"
                >
                  {linking ? (
                    <>
                      <Loader2 className="h-3 w-3 animate-spin" />
                      Linking...
                    </>
                  ) : (
                    <>
                      <Link2 className="h-3 w-3" />
                      Insert into .env
                    </>
                  )}
                </button>
              </div>
            </>
          )}
        </>
      )}
    </div>
  );
}