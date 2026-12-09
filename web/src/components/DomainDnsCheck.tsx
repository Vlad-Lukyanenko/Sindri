import { useCallback, useEffect, useRef, useState } from "react";
import { AlertTriangle, CheckCircle2, Loader2 } from "lucide-react";
import { serversApi } from "../api";
import type { DnsVerificationResult, Server } from "../types";

const DOMAIN_PATTERN = /^(?:\*\.)?(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$/;

export function normalizeCustomDomain(value: string) {
  const authority = value.trim().replace(/^https?:\/\//i, "").split(/[/?#]/, 1)[0];
  const [host, port, ...extra] = authority.split(":");
  if (extra.length || (port !== undefined && (!/^\d+$/.test(port) || Number(port) > 65535))) {
    return null;
  }
  const domain = host.replace(/\.$/, "").toLowerCase();
  return domain.length <= 253 && !/\s/.test(domain) && DOMAIN_PATTERN.test(domain) ? domain : null;
}

export function useDomainDnsCheck(server: Server, domain: string | null, autoCheck: boolean) {
  const key = JSON.stringify([server.id, server.host, domain]);
  const [state, setState] = useState<{ key: string; result: DnsVerificationResult | null }>();
  const inFlight = useRef<{
    key: string;
    controller: AbortController;
    promise: Promise<DnsVerificationResult | null>;
  }>(null);
  const timer = useRef<number>(undefined);

  const check = useCallback(() => {
    window.clearTimeout(timer.current);
    if (!domain) return Promise.resolve(null);
    if (inFlight.current?.key === key) return inFlight.current.promise;
    inFlight.current?.controller.abort();

    const controller = new AbortController();
    setState({ key, result: null });
    const promise = serversApi.verifyDns(server.id, domain, controller.signal)
      .catch((): DnsVerificationResult => ({
        domain,
        expectedIp: null,
        resolvedIps: [],
        status: "Error",
        isMatch: false,
        message: "The DNS check could not be completed. Try again.",
      }))
      .then((result) => {
        if (controller.signal.aborted) return null;
        setState({ key, result });
        return result;
      })
      .finally(() => {
        if (inFlight.current?.controller === controller) inFlight.current = null;
      });

    inFlight.current = { key, controller, promise };
    return promise;
  }, [domain, key, server.id]);

  useEffect(() => {
    if (domain && autoCheck) timer.current = window.setTimeout(() => void check(), 550);
    return () => {
      window.clearTimeout(timer.current);
      if (inFlight.current?.key === key) {
        inFlight.current.controller.abort();
        inFlight.current = null;
      }
    };
  }, [domain, autoCheck, key, check]);

  return {
    check,
    checking: state?.key === key && state.result === null,
    result: state?.key === key ? state.result : null,
  };
}

export function DomainDnsCheck({
  dns,
  disabled,
  confirmation,
}: {
  dns: ReturnType<typeof useDomainDnsCheck>;
  disabled: boolean;
  confirmation?: { label: string; onContinue: () => void };
}) {
  const { checking, result } = dns;
  const warningRef = useRef<HTMLDivElement>(null);
  const showConfirmation = Boolean(confirmation && result && !result.isMatch);

  useEffect(() => {
    if (showConfirmation) warningRef.current?.scrollIntoView({ block: "nearest" });
  }, [showConfirmation]);

  return (
    <div className="mt-2 space-y-2">
      <button
        type="button"
        disabled={disabled || checking}
        onClick={() => void dns.check()}
        className="inline-flex items-center gap-1.5 rounded-lg border border-strong bg-elevated px-2.5 py-1 text-xs font-medium text-secondary hover:text-primary disabled:opacity-50 cursor-pointer"
      >
        {checking && <Loader2 aria-hidden="true" className="h-3.5 w-3.5 animate-spin" />}
        {checking ? "Checking DNS…" : "Check DNS"}
      </button>
      <div aria-live="polite">
        {result?.isMatch ? (
          <p className="flex items-center gap-1.5 text-xs font-medium text-success">
            <CheckCircle2 aria-hidden="true" className="h-3.5 w-3.5 shrink-0" />
            DNS verified → <span className="break-all font-mono">{result.expectedIp}</span>
          </p>
        ) : result && (
          <div ref={warningRef} className="flex gap-2 rounded-lg border border-warning/40 bg-warning/10 p-2.5 text-xs text-primary">
            <AlertTriangle aria-hidden="true" className="mt-0.5 h-4 w-4 shrink-0 text-warning" />
            <div className="min-w-0 space-y-1.5">
              <p className="font-medium text-warning">{result.message}</p>
              <dl className="grid grid-cols-[auto_1fr] gap-x-2 gap-y-1">
                <dt className="text-secondary">Expected IP</dt>
                <dd className="break-all font-mono">{result.expectedIp ?? "Unavailable"}</dd>
                <dt className="text-secondary">Actual IP</dt>
                <dd className="break-words font-mono">
                  {result.resolvedIps.length
                    ? result.resolvedIps.join(", ")
                    : result.status === "NotFound" ? "No A/AAAA record found" : "Unavailable"}
                </dd>
              </dl>
              {confirmation && (
                <>
                  <p className="text-secondary">Continuing may cause Caddy’s certificate request to fail.</p>
                  <button
                    type="button"
                    disabled={disabled}
                    onClick={(event) => {
                      if (event.currentTarget.form?.reportValidity()) confirmation.onContinue();
                    }}
                    className="rounded-lg border border-warning/50 px-2.5 py-1 font-medium text-warning hover:bg-warning/15 disabled:opacity-50 cursor-pointer"
                  >
                    {confirmation.label}
                  </button>
                </>
              )}
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
