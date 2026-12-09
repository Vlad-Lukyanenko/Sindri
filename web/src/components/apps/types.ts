// Shared TypeScript types and constants used across app cards, catalog, deployment,
// and post-install editors. Domain/API models are imported from src/types.ts and are
// intentionally not duplicated here.

export const APP_NAME_REGEX = /^[a-z0-9-]+$/;
export const DB_NAME_REGEX = /^[a-zA-Z_][a-zA-Z0-9_]{0,62}$/;

export type SaveMode = "save" | "deploy" | "apply";

export const DNS_OVERRIDE_LABELS: Record<SaveMode, string> = {
  save: "Save Anyway",
  deploy: "Deploy Anyway",
  apply: "Save & Apply Anyway",
};

export const ENV_VALUE_MASK = "••••••••";

export interface EnvRow {
  id: string;
  isVar: boolean;
  key: string;
  value: string;
  line: string; // full original line for comment/blank rows
  revealed: boolean;
}
