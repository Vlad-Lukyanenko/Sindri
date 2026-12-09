import {
  Activity,
  Bot,
  Cloud,
  ExternalLink,
  GitBranch,
  Image,
  Kanban,
  MessageCircle,
  MessageSquare,
  Package,
  Shield,
  ShieldCheck,
} from "lucide-react";
import type { CatalogAppTemplate, Server, ServerMetrics } from "../../types";
import { CatalogResourceBadges } from "../CatalogResourceInfo";
import { architectureCompatibility } from "./catalogModel";

function AppTemplateIcon({ icon }: { icon: string }) {
  switch (icon) {
    case "shield":
      return <Shield className="h-5 w-5 text-emerald-400" />;
    case "shield-check":
      return <ShieldCheck className="h-5 w-5 text-emerald-400" />;
    case "cloud":
      return <Cloud className="h-5 w-5 text-accent-text" />;
    case "message-square":
      return <MessageSquare className="h-5 w-5 text-accent-text" />;
    case "message-circle":
      return <MessageCircle className="h-5 w-5 text-accent-text" />;
    case "image":
      return <Image className="h-5 w-5 text-accent-text" />;
    case "activity":
      return <Activity className="h-5 w-5 text-emerald-400" />;
    case "git-branch":
      return <GitBranch className="h-5 w-5 text-accent-text" />;
    case "kanban":
      return <Kanban className="h-5 w-5 text-accent-text" />;
    case "bot":
      return <Bot className="h-5 w-5 text-accent-text" />;
    default:
      return <Package className="h-5 w-5 text-accent-text" />;
  }
}

interface CatalogGridProps {
  categories: { category: string; items: CatalogAppTemplate[] }[];
  server: Server;
  metrics: ServerMetrics | null;
  onSelectTemplate: (template: CatalogAppTemplate) => void;
}

export function CatalogGrid({ categories, server, metrics, onSelectTemplate }: CatalogGridProps) {
  if (categories.length === 0) {
    return (
      <div className="py-12 text-center text-sm text-secondary">
        No catalog applications available in this category.
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {categories.map(({ category, items }) => (
        <section key={category}>
          <div className="mb-3 flex items-center gap-3">
            <h3 className="text-xs font-semibold uppercase tracking-wider text-secondary">
              {category}
            </h3>
            <div className="h-px flex-1 bg-elevated/80" />
          </div>

          <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
            {items.map((tpl) => {
              const architecture = architectureCompatibility(tpl, server);
              const portBadges = [
                ...tpl.extraPorts.map(
                  (p) => `${p.protocol.toUpperCase()} :${p.defaultHostPort}`
                ),
                ...(tpl.exposeHostWebPort && tpl.defaultHostPort
                  ? [`Web :${tpl.defaultHostPort}`]
                  : []),
                ...(!tpl.exposeHostWebPort && tpl.vpnStaticIp
                  ? [`VPN ${tpl.vpnStaticIp}`]
                  : []),
                ...(!tpl.exposeHostWebPort && tpl.requireDomain
                  ? ["HTTPS Domain"]
                  : []),
              ];

              return (
                <div key={tpl.id} className="group relative">
                  <button
                    type="button"
                    onClick={() => onSelectTemplate(tpl)}
                    className="flex h-full w-full flex-col justify-between rounded-xl border border-subtle bg-input/60 p-4 text-left transition group-hover:border-accent/50 group-hover:bg-elevated/60 cursor-pointer"
                  >
                    <div>
                      <div className={`flex items-center gap-2.5 ${tpl.websiteUrl ? "pr-8" : ""}`}>
                        <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-lg bg-card ring-1 ring-subtle transition group-hover:ring-accent/40">
                          <AppTemplateIcon icon={tpl.icon} />
                        </div>
                        <div>
                          <div className="text-sm font-semibold text-primary">{tpl.name}</div>
                          <div className="text-[11px] text-secondary">{tpl.category}</div>
                        </div>
                      </div>

                      <p className="mt-3 text-xs leading-relaxed text-secondary">
                        {tpl.description}
                      </p>
                    </div>

                    <div className="mt-3 w-full">
                      <CatalogResourceBadges template={tpl} metrics={metrics} />
                      {architecture && (
                        <p
                          className={`mt-2 text-[11px] ${
                            architecture.blocked ? "text-warning" : "text-secondary"
                          }`}
                        >
                          {architecture.message}
                        </p>
                      )}
                      <div className="mt-3 flex flex-wrap items-center justify-between gap-2 border-t border-subtle/80 pt-3 text-[11px]">
                        <span className="truncate font-mono text-muted">{tpl.dockerImage}</span>
                        <div className="flex flex-wrap items-center gap-1">
                          {portBadges.map((badge) => (
                            <span
                              key={badge}
                              className="shrink-0 rounded bg-elevated px-2 py-0.5 font-mono text-secondary"
                            >
                              {badge}
                            </span>
                          ))}
                        </div>
                      </div>
                    </div>
                  </button>
                  {tpl.websiteUrl && (
                    <a
                      href={tpl.websiteUrl}
                      onClick={(e) => e.stopPropagation()}
                      target="_blank"
                      rel="noopener noreferrer"
                      title={tpl.websiteUrl}
                      aria-label={`Open ${tpl.name} website in a new tab`}
                      className="absolute right-4 top-4 inline-flex h-7 w-7 items-center justify-center rounded-md text-secondary transition hover:bg-elevated hover:text-primary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
                    >
                      <ExternalLink aria-hidden="true" className="h-3.5 w-3.5" />
                    </a>
                  )}
                </div>
              );
            })}
          </div>
        </section>
      ))}
    </div>
  );
}