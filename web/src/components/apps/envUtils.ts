import { DB_NAME_REGEX, ENV_VALUE_MASK, type EnvRow } from "./types";

let envRowIdSeq = 0;
export const nextEnvRowId = () => `env-row-${envRowIdSeq++}`;

export function suggestDbName(appName: string, fallback: string | null): string {
  const sanitized = appName
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_")
    .replace(/^_+/, "");
  if (sanitized && DB_NAME_REGEX.test(sanitized)) {
    return sanitized;
  }
  return fallback ?? "app_db";
}

export function mergeEnvLines(existing: string, incoming: string): string {
  const lines = existing ? existing.split(/\r?\n/) : [];
  const incomingLines = incoming
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter(Boolean);

  for (const newLine of incomingLines) {
    const eqIdx = newLine.indexOf("=");
    if (eqIdx <= 0) {
      lines.push(newLine);
      continue;
    }
    const key = newLine.slice(0, eqIdx).trim();
    const existingIdx = lines.findIndex((line) => {
      const trimmed = line.trim();
      return trimmed.startsWith(`${key}=`);
    });
    if (existingIdx >= 0) {
      lines[existingIdx] = newLine;
    } else {
      lines.push(newLine);
    }
  }

  return lines.join("\n").replace(/^\n+/, "");
}

export function splitEnvLine(line: string): {
  isVar: boolean;
  eqIdx: number;
  key: string;
  value: string;
} {
  const eqIdx = line.indexOf("=");
  if (eqIdx <= 0) {
    return { isVar: false, eqIdx, key: "", value: "" };
  }
  const key = line.slice(0, eqIdx).trim();
  const isVar = key !== "" && !/\s/.test(key) && !key.startsWith("#");
  return { isVar, eqIdx, key, value: isVar ? line.slice(eqIdx + 1) : "" };
}

export function parseEnvRows(raw: string): EnvRow[] {
  const lines = raw ? raw.split(/\r?\n/) : [];
  return lines.map((line) => {
    const parsed = splitEnvLine(line);
    return {
      id: nextEnvRowId(),
      isVar: parsed.isVar,
      key: parsed.key,
      value: parsed.value,
      line: parsed.isVar ? "" : line,
      revealed: false,
    };
  });
}

export function serializeEnvRows(rows: EnvRow[]): string {
  return rows
    .map((row) => {
      if (!row.isVar) return row.line;
      if (row.key === "" && row.value === "") return null; // skip empty placeholder rows
      return `${row.key}=${row.value}`;
    })
    .filter((line): line is string => line !== null)
    .join("\n");
}

export function maskEnvText(raw: string): string {
  const lines = raw ? raw.split(/\r?\n/) : [];
  return lines
    .map((line) => {
      const parsed = splitEnvLine(line);
      return parsed.isVar ? `${line.slice(0, parsed.eqIdx + 1)}${ENV_VALUE_MASK}` : line;
    })
    .join("\n");
}
