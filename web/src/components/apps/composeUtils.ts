import { isMap, parseDocument } from "yaml";

export function validateCompose(content: string): string | null {
  if (!content.trim()) return "Compose file content cannot be empty.";
  const document = parseDocument(content, { prettyErrors: true });
  if (document.errors.length > 0) {
    return `Invalid Compose YAML: ${document.errors[0].message.split("\n")[0]}`;
  }
  const services = isMap(document.contents) ? document.contents.get("services") : null;
  return isMap(services) && services.items.length > 0
    ? null
    : "Compose YAML must contain a non-empty top-level services mapping.";
}
