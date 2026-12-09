import { useState } from "react";
import { servicesApi } from "../../api";
import type { ServiceLinkPreset } from "../../types";
import { suggestDbName } from "./envUtils";
import { DB_NAME_REGEX } from "./types";

export interface UseServiceLinkReturn {
  linkOpen: boolean;
  setLinkOpen: (value: boolean) => void;
  toggleLinkPopover: () => void;
  handleLinkService: () => Promise<void>;
  linkLoading: boolean;
  linkPresets: ServiceLinkPreset[];
  linkError: string | null;
  selectedLinkService: ServiceLinkPreset | null;
  selectedLinkServiceId: string;
  setSelectedLinkServiceId: (value: string) => void;
  selectedPresetId: string;
  setSelectedPresetId: (value: string) => void;
  linkDbName: string;
  setLinkDbName: (value: string) => void;
  linkCreateDb: boolean;
  setLinkCreateDb: (value: boolean) => void;
  linkRedisDbIndex: string;
  setLinkRedisDbIndex: (value: string) => void;
  linking: boolean;
  selectLinkService: (svc: ServiceLinkPreset) => void;
}

export function useServiceLink(
  serverId: string,
  name: string,
  onLinked: (envLines: string, message: string) => void
): UseServiceLinkReturn {
  const [linkOpen, setLinkOpen] = useState(false);
  const [linkLoading, setLinkLoading] = useState(false);
  const [linkPresets, setLinkPresets] = useState<ServiceLinkPreset[]>([]);
  const [linkError, setLinkError] = useState<string | null>(null);
  const [selectedLinkServiceId, setSelectedLinkServiceId] = useState<string>("");
  const [selectedPresetId, setSelectedPresetId] = useState<string>("");
  const [linkDbName, setLinkDbName] = useState<string>("");
  const [linkCreateDb, setLinkCreateDb] = useState<boolean>(true);
  const [linkRedisDbIndex, setLinkRedisDbIndex] = useState<string>("0");
  const [linking, setLinking] = useState(false);

  const selectedLinkService =
    linkPresets.find((s) => s.serviceId === selectedLinkServiceId) ?? null;

  const selectLinkService = (svc: ServiceLinkPreset) => {
    setSelectedLinkServiceId(svc.serviceId);
    setSelectedPresetId(svc.presets[0]?.id ?? "");
    setLinkDbName(
      svc.supportsCustomDatabase ? suggestDbName(name, svc.defaultDatabaseName) : ""
    );
    setLinkCreateDb(svc.autoCreatesDatabase);
    setLinkRedisDbIndex("0");
    setLinkError(null);
  };

  const toggleLinkPopover = async () => {
    if (linkOpen) {
      setLinkOpen(false);
      return;
    }
    setLinkOpen(true);
    setLinkError(null);
    setLinkLoading(true);
    try {
      const list = await servicesApi.getLinkPresets(serverId);
      setLinkPresets(list);
      if (list.length > 0) {
        const current = list.find((s) => s.serviceId === selectedLinkServiceId) ?? list[0];
        selectLinkService(current);
      } else {
        setSelectedLinkServiceId("");
        setSelectedPresetId("");
      }
    } catch (err) {
      setLinkError(err instanceof Error ? err.message : "Failed to load deployed services.");
    } finally {
      setLinkLoading(false);
    }
  };

  const handleLinkService = async () => {
    if (!selectedLinkService) return;
    setLinkError(null);

    const trimmedDb = linkDbName.trim();
    if (selectedLinkService.supportsCustomDatabase) {
      if (!DB_NAME_REGEX.test(trimmedDb)) {
        setLinkError(
          "Database name must start with a letter or underscore and contain only letters, digits, and underscores (max 63 chars)."
        );
        return;
      }
    }

    let parsedRedisIdx: number | undefined;
    if (selectedLinkService.supportsRedisDbIndex) {
      parsedRedisIdx = Number(linkRedisDbIndex);
      if (!Number.isInteger(parsedRedisIdx) || parsedRedisIdx < 0 || parsedRedisIdx > 15) {
        setLinkError("Redis DB index must be an integer between 0 and 15.");
        return;
      }
    }

    setLinking(true);
    try {
      const res = await servicesApi.linkService(serverId, selectedLinkService.serviceId, {
        presetId: selectedPresetId || undefined,
        databaseName: selectedLinkService.supportsCustomDatabase ? trimmedDb : undefined,
        redisDbIndex: parsedRedisIdx,
        createDatabase: selectedLinkService.autoCreatesDatabase ? linkCreateDb : false,
      });

      onLinked(
        res.envLines,
        res.message ?? `Linked ${selectedLinkService.instanceName} to .env`
      );
    } catch (err) {
      setLinkError(err instanceof Error ? err.message : "Failed to link service.");
    } finally {
      setLinking(false);
    }
  };

  return {
    linkOpen,
    setLinkOpen,
    toggleLinkPopover,
    handleLinkService,
    linkLoading,
    linkPresets,
    linkError,
    selectedLinkService,
    selectedLinkServiceId,
    setSelectedLinkServiceId,
    selectedPresetId,
    setSelectedPresetId,
    linkDbName,
    setLinkDbName,
    linkCreateDb,
    setLinkCreateDb,
    linkRedisDbIndex,
    setLinkRedisDbIndex,
    linking,
    selectLinkService,
  };
}