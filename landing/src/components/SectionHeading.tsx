interface SectionHeadingProps {
  eyebrow: string;
  title: string;
  description?: string;
  align?: "center" | "left";
}

export function SectionHeading({
  eyebrow,
  title,
  description,
  align = "center",
}: SectionHeadingProps) {
  const alignment = align === "center" ? "text-center items-center" : "text-left items-start";

  return (
    <div className={`flex max-w-2xl flex-col ${align === "center" ? "mx-auto" : ""} gap-3 ${alignment}`}>
      <span className="text-xs font-semibold uppercase tracking-[0.18em] text-accent-text">
        {eyebrow}
      </span>
      <h2 className="text-3xl font-semibold tracking-tight text-primary sm:text-4xl">
        {title}
      </h2>
      {description && (
        <p className="text-base leading-relaxed text-secondary">{description}</p>
      )}
    </div>
  );
}