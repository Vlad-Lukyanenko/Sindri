import { useEffect, useState } from "react";
import { KeyRound, Loader2 } from "lucide-react";
import { serversApi } from "../api";
import type { Server, ServerSshKey } from "../types";
import { PrivateKeyField, PublicKeyField, sshKeyFileName } from "./SshKeyParts";

/** "SSH Access & Keys" section for an existing server. The private key is fetched only on demand. */
export function SshAccessSection({ server }: { server: Server }) {
  const [info, setInfo] = useState<ServerSshKey | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    serversApi
      .getSshKey(server.id, false)
      .then((data) => !cancelled && setInfo(data))
      .catch((err) => !cancelled && setError(err instanceof Error ? err.message : "Failed to load SSH key."));
    return () => {
      cancelled = true;
    };
  }, [server.id]);

  return (
    <div className="space-y-3 rounded-xl border border-subtle bg-app/50 p-3.5">
      <div className="flex items-center gap-2">
        <KeyRound className="h-4 w-4 text-accent-text" />
        <h3 className="text-sm font-semibold text-primary">SSH Access &amp; Keys</h3>
      </div>

      {error && <p className="text-xs text-danger">{error}</p>}
      {!info && !error && (
        <div className="flex items-center gap-2 text-xs text-secondary">
          <Loader2 className="h-3.5 w-3.5 animate-spin" /> Loading…
        </div>
      )}

      {info && (
        <>
          <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-xs">
            <dt className="text-secondary">Key type</dt>
            <dd className="font-mono text-primary">{info.keyType}</dd>
            <dt className="text-secondary">Fingerprint</dt>
            <dd className="break-all font-mono text-primary">{info.fingerprint}</dd>
          </dl>
          <PublicKeyField value={info.publicKey} />
          <PrivateKeyField
            fileName={sshKeyFileName(server.name)}
            loadKey={async () => {
              const full = await serversApi.getSshKey(server.id, true);
              if (!full.privateKey) throw new Error("Private key is unavailable.");
              return full.privateKey;
            }}
          />
        </>
      )}
    </div>
  );
}
