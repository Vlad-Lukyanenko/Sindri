import { useState } from "react";
import { nextEnvRowId, parseEnvRows, serializeEnvRows } from "./envUtils";
import type { EnvRow } from "./types";

export type EnvMode = "kv" | "raw";

export interface UseEnvEditorReturn {
  envVars: string;
  setEnvVars: (value: string) => void;
  envRows: EnvRow[];
  setEnvRows: (rows: EnvRow[]) => void;
  envMode: EnvMode;
  rawRevealed: boolean;
  setRawRevealed: (value: boolean) => void;
  copiedRowId: string | null;
  envVarRows: EnvRow[];
  allEnvRevealed: boolean;
  updateEnvRow: (id: string, patch: Partial<EnvRow>) => void;
  addEnvRow: () => void;
  removeEnvRow: (id: string) => void;
  setAllEnvRevealed: (revealed: boolean) => void;
  switchEnvMode: (mode: EnvMode) => void;
  handleCopyEnvValue: (row: EnvRow) => void;
  resetEnvRows: (raw: string) => void;
}

export function useEnvEditor(initialVars: string): UseEnvEditorReturn {
  const [envVars, setEnvVars] = useState(initialVars);
  const [envRows, setEnvRows] = useState<EnvRow[]>(() => parseEnvRows(initialVars));
  const [envMode, setEnvMode] = useState<EnvMode>("kv");
  const [rawRevealed, setRawRevealed] = useState(false);
  const [copiedRowId, setCopiedRowId] = useState<string | null>(null);

  const envVarRows = envRows.filter((row) => row.isVar);
  const allEnvRevealed = envVarRows.length > 0 && envVarRows.every((row) => row.revealed);

  const syncEnvVarsFromRows = (rows: EnvRow[]) => {
    setEnvRows(rows);
    setEnvVars(serializeEnvRows(rows));
  };

  const updateEnvRow = (id: string, patch: Partial<EnvRow>) => {
    syncEnvVarsFromRows(envRows.map((row) => (row.id === id ? { ...row, ...patch } : row)));
  };

  const addEnvRow = () => {
    syncEnvVarsFromRows([
      ...envRows,
      { id: nextEnvRowId(), isVar: true, key: "", value: "", line: "", revealed: true },
    ]);
  };

  const removeEnvRow = (id: string) => {
    syncEnvVarsFromRows(envRows.filter((row) => row.id !== id));
  };

  const setAllEnvRevealed = (revealed: boolean) => {
    syncEnvVarsFromRows(envRows.map((row) => (row.isVar ? { ...row, revealed } : row)));
  };

  const switchEnvMode = (mode: EnvMode) => {
    if (mode === envMode) return;
    setCopiedRowId(null);
    setRawRevealed(false);
    if (mode === "raw") {
      setEnvVars(serializeEnvRows(envRows));
      setEnvMode("raw");
    } else {
      // Re-parse from envVars and re-mask every row.
      setEnvRows(parseEnvRows(envVars));
      setEnvMode("kv");
    }
  };

  const handleCopyEnvValue = async (row: EnvRow) => {
    try {
      await navigator.clipboard.writeText(row.value);
      setCopiedRowId(row.id);
      window.setTimeout(() => setCopiedRowId((prev) => (prev === row.id ? null : prev)), 1500);
    } catch {
      // Clipboard unavailable (e.g. insecure context) — keep the mask and skip feedback.
    }
  };

  const resetEnvRows = (raw: string) => {
    setEnvVars(raw);
    setEnvRows(parseEnvRows(raw));
    setEnvMode("kv");
    setRawRevealed(false);
    setCopiedRowId(null);
  };

  return {
    envVars,
    setEnvVars,
    envRows,
    setEnvRows,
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
    resetEnvRows,
  };
}
