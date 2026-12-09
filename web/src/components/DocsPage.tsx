import { useEffect, useRef } from "react";
import { ArrowLeft, ArrowRight, BookOpen } from "lucide-react";
import {
  DOC_CATEGORIES,
  DOCS_REGISTRY,
  getDocArticle,
} from "../docs/docsRegistry";

interface DocsPageProps {
  activeDocId: string;
  onSelectDoc: (docId: string) => void;
}

export function DocsPage({ activeDocId, onSelectDoc }: DocsPageProps) {
  const scrollContainerRef = useRef<HTMLDivElement | null>(null);

  const activeDoc = getDocArticle(activeDocId);
  const activeIndex = DOCS_REGISTRY.findIndex((doc) => doc.id === activeDoc.id);
  const prevDoc = activeIndex > 0 ? DOCS_REGISTRY[activeIndex - 1] : null;
  const nextDoc =
    activeIndex >= 0 && activeIndex < DOCS_REGISTRY.length - 1
      ? DOCS_REGISTRY[activeIndex + 1]
      : null;

  const ArticleComponent = activeDoc.component;
  const ActiveIcon = activeDoc.icon;

  const groupedCategories = DOC_CATEGORIES.map((category) => ({
    category,
    articles: DOCS_REGISTRY.filter((doc) => doc.category === category),
  })).filter((group) => group.articles.length > 0);

  useEffect(() => {
    if (scrollContainerRef.current) {
      scrollContainerRef.current.scrollTop = 0;
    }
  }, [activeDoc.id]);

  return (
    <div className="flex flex-1 flex-col overflow-hidden">
      {/* Top Bar */}
      <header className="flex shrink-0 flex-wrap items-center justify-between gap-3 border-b border-subtle bg-card/50 px-4 py-4 sm:px-6">
        <div className="flex items-center gap-3">
          <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-accent/15 text-accent-text ring-1 ring-accent/30">
            <BookOpen className="h-4.5 w-4.5" />
          </div>
          <div>
            <h2 className="text-lg font-semibold tracking-tight text-primary">
              Documentation
            </h2>
            <p className="mt-0.5 text-xs text-secondary">
              Guides for connecting servers, building containers, Auto-HTTPS, private WireGuard &amp; AdGuard DNS, Matrix (Synapse), and Uptime Kuma
            </p>
          </div>
        </div>
      </header>

      {/* Two-column Documentation Body */}
      <div
        ref={scrollContainerRef}
        className="flex-1 overflow-y-auto"
      >
        <div className="flex min-h-full flex-col lg:flex-row">
          {/* Left Column: Sticky Table of Contents (~240px) */}
          <aside className="border-b border-subtle bg-sidebar/40 p-4 lg:sticky lg:top-0 lg:h-[calc(100vh-73px)] lg:w-60 lg:shrink-0 lg:overflow-y-auto lg:border-r lg:border-b-0">
            <div className="mb-4 px-2">
              <p className="text-xs font-semibold tracking-tight text-primary">
                Documentation
              </p>
              <p className="mt-0.5 text-[11px] text-muted">
                {DOCS_REGISTRY.length} articles
              </p>
            </div>

            <nav className="space-y-5" aria-label="Documentation sections">
              {groupedCategories.map(({ category, articles }) => (
                <div key={category} className="space-y-1">
                  <h3 className="px-2 pb-1 text-[11px] font-semibold uppercase tracking-wider text-muted">
                    {category}
                  </h3>
                  {articles.map((article) => {
                    const isActive = article.id === activeDoc.id;
                    const Icon = article.icon;
                    return (
                      <button
                        key={article.id}
                        type="button"
                        onClick={() => onSelectDoc(article.id)}
                        className={`flex w-full items-center gap-2.5 rounded-lg px-2.5 py-2 text-left text-xs font-medium transition cursor-pointer ${
                          isActive
                            ? "bg-elevated text-primary ring-1 ring-inset ring-accent/40"
                            : "text-secondary hover:bg-card-hover/60 hover:text-primary"
                        }`}
                      >
                        <Icon
                          className={`h-3.5 w-3.5 shrink-0 ${
                            isActive ? "text-accent-text" : "text-muted"
                          }`}
                        />
                        <span className="truncate">{article.title}</span>
                      </button>
                    );
                  })}
                </div>
              ))}
            </nav>
          </aside>

          {/* Right Column: Reading Area (max-w-4xl) */}
          <div className="min-w-0 flex-1 px-4 py-5 pb-[max(1.5rem,env(safe-area-inset-bottom))] sm:px-6 sm:py-6 lg:px-10 lg:py-8">
            <article className="mx-auto max-w-4xl space-y-8">
              {/* Article Title Header */}
              <div className="border-b border-subtle pb-5">
                <div className="flex items-center gap-2">
                  <span className="inline-flex items-center rounded-full bg-accent/15 px-2.5 py-0.5 text-[11px] font-medium text-accent-text ring-1 ring-accent/30">
                    {activeDoc.category}
                  </span>
                </div>
                <div className="mt-3 flex items-start gap-3">
                  <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-elevated text-accent-text ring-1 ring-subtle">
                    <ActiveIcon className="h-5 w-5" />
                  </div>
                  <div className="min-w-0">
                    <h1 className="text-xl font-semibold tracking-tight text-primary">
                      {activeDoc.title}
                    </h1>
                    <p className="mt-1 text-sm leading-relaxed text-secondary">
                      {activeDoc.description}
                    </p>
                  </div>
                </div>
              </div>

              {/* Article Content */}
              <ArticleComponent />

              {/* Previous / Next Navigation */}
              <footer className="grid grid-cols-1 gap-3 border-t border-subtle pt-6 sm:grid-cols-2">
                {prevDoc ? (
                  <button
                    type="button"
                    onClick={() => onSelectDoc(prevDoc.id)}
                    className="group flex items-center gap-3 rounded-xl border border-subtle bg-card px-4 py-3 text-left transition hover:border-strong hover:bg-card-hover/60 cursor-pointer"
                  >
                    <ArrowLeft className="h-4 w-4 shrink-0 text-muted transition group-hover:-translate-x-0.5 group-hover:text-accent-text" />
                    <div className="min-w-0">
                      <p className="text-[11px] font-medium text-muted">
                        Previous
                      </p>
                      <p className="truncate text-xs font-semibold text-primary">
                        {prevDoc.title}
                      </p>
                    </div>
                  </button>
                ) : (
                  <div className="hidden sm:block" />
                )}

                {nextDoc && (
                  <button
                    type="button"
                    onClick={() => onSelectDoc(nextDoc.id)}
                    className="group flex items-center justify-end gap-3 rounded-xl border border-subtle bg-card px-4 py-3 text-right transition hover:border-strong hover:bg-card-hover/60 cursor-pointer"
                  >
                    <div className="min-w-0">
                      <p className="text-[11px] font-medium text-muted">Next</p>
                      <p className="truncate text-xs font-semibold text-primary">
                        {nextDoc.title}
                      </p>
                    </div>
                    <ArrowRight className="h-4 w-4 shrink-0 text-muted transition group-hover:translate-x-0.5 group-hover:text-accent-text" />
                  </button>
                )}
              </footer>
            </article>
          </div>
        </div>
      </div>
    </div>
  );
}
