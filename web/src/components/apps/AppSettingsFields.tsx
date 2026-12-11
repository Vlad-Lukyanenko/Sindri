import { BookOpen, FileCode, Layers3, Lock } from "lucide-react";
import type { AppDeploymentMode } from "../../types";

interface AppSettingsFieldsProps {
  isEdit: boolean;
  isCompose: boolean;
  isInline: boolean;
  deploymentMode: AppDeploymentMode;
  onDeploymentModeChange: (mode: AppDeploymentMode) => void;
  name: string;
  onNameChange: (value: string) => void;
  branch: string;
  onBranchChange: (value: string) => void;
  repoUrl: string;
  onRepoUrlChange: (value: string) => void;
  gitToken: string;
  onGitTokenChange: (value: string) => void;
  clearGitToken: boolean;
  onClearGitTokenChange: (value: boolean) => void;
  hasGitToken: boolean;
  composeContent: string;
  onComposeContentChange: (value: string) => void;
  dockerfilePath: string;
  onDockerfilePathChange: (value: string) => void;
  composeFilePath: string;
  onComposeFilePathChange: (value: string) => void;
  targetServiceName: string;
  onTargetServiceNameChange: (value: string) => void;
  containerPort: string;
  onContainerPortChange: (value: string) => void;
  domain: string;
  onOpenDocs?: (docId?: string) => void;
}

export function AppSettingsFields({
  isEdit,
  isCompose,
  isInline,
  deploymentMode,
  onDeploymentModeChange,
  name,
  onNameChange,
  branch,
  onBranchChange,
  repoUrl,
  onRepoUrlChange,
  gitToken,
  onGitTokenChange,
  clearGitToken,
  onClearGitTokenChange,
  hasGitToken,
  composeContent,
  onComposeContentChange,
  dockerfilePath,
  onDockerfilePathChange,
  composeFilePath,
  onComposeFilePathChange,
  targetServiceName,
  onTargetServiceNameChange,
  containerPort,
  onContainerPortChange,
  domain,
  onOpenDocs,
}: AppSettingsFieldsProps) {
  return (
    <>
      {!isEdit ? (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className="block text-xs font-medium text-secondary">
            Deployment Mode
            <select
              value={isCompose ? "compose" : "dockerfile"}
              onChange={(e) =>
                onDeploymentModeChange(e.target.value === "compose" ? "GitCompose" : "Dockerfile")
              }
              className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary focus:border-accent focus:outline-none"
            >
              <option value="dockerfile">Dockerfile</option>
              <option value="compose">Docker Compose</option>
            </select>
          </label>
          {isCompose && (
            <label className="block text-xs font-medium text-secondary">
              Compose Source
              <select
                value={deploymentMode}
                onChange={(e) =>
                  onDeploymentModeChange(e.target.value === "InlineCompose" ? "InlineCompose" : "GitCompose")
                }
                className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 text-sm text-primary focus:border-accent focus:outline-none"
              >
                <option value="GitCompose">From Git Repository</option>
                <option value="InlineCompose">Paste YAML</option>
              </select>
            </label>
          )}
        </div>
      ) : (
        isCompose && (
          <span className="inline-flex items-center gap-1.5 rounded-md bg-elevated px-2 py-1 text-xs text-secondary">
            <Layers3 className="h-3.5 w-3.5 text-accent-text" />
            {isInline ? "Docker Compose · Pasted YAML" : "Docker Compose · Git Repository"}
          </span>
        )
      )}

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <div>
          <label className="mb-1 block text-xs font-medium text-secondary">App Name</label>
          <input
            type="text"
            name="sindri_app_name"
            autoComplete="off"
            data-1p-ignore="true"
            data-lpignore="true"
            required
            disabled={isEdit}
            value={name}
            onChange={(e) => onNameChange(e.target.value.toLowerCase())}
            placeholder="my-web-api"
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-60"
          />
        </div>
        {!isInline && (
          <div>
            <label className="mb-1 block text-xs font-medium text-secondary">Branch</label>
            <input
              type="text"
              name="sindri_git_branch"
              autoComplete="off"
              required
              value={branch}
              onChange={(e) => onBranchChange(e.target.value)}
              placeholder="main"
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
          </div>
        )}
      </div>

      {!isInline && (
        <>
          <div>
            <label className="mb-1 block text-xs font-medium text-secondary">
              Git Repository URL (HTTPS)
            </label>
            <input
              type="url"
              name="git_repo_url"
              autoComplete="off"
              data-1p-ignore="true"
              data-lpignore="true"
              required
              value={repoUrl}
              onChange={(e) => onRepoUrlChange(e.target.value)}
              placeholder="https://github.com/user/repo.git"
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
          </div>

          <div>
            <label className="mb-1 flex items-center gap-1.5 text-xs font-medium text-secondary">
              <Lock className="h-3.5 w-3.5 text-secondary" />
              Git Access Token (optional, for private repos)
            </label>
            <input
              type="password"
              name="git_access_token"
              autoComplete="new-password"
              data-1p-ignore="true"
              data-lpignore="true"
              disabled={clearGitToken}
              value={gitToken}
              onChange={(e) => onGitTokenChange(e.target.value)}
              placeholder={
                isEdit && hasGitToken
                  ? "•••••••• (leave blank to keep existing token)"
                  : "ghp_... or GitLab PAT"
              }
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none disabled:opacity-50"
            />
            {isEdit && hasGitToken && (
              <label className="mt-1.5 inline-flex items-center gap-2 text-xs text-secondary cursor-pointer">
                <input
                  type="checkbox"
                  checked={clearGitToken}
                  onChange={(e) => onClearGitTokenChange(e.target.checked)}
                  className="rounded border-strong bg-input"
                />
                Remove saved Git token
              </label>
            )}
          </div>
        </>
      )}

      {isInline && !isEdit && (
        <label className="block text-xs font-medium text-secondary">
          <span className="mb-1 flex items-center gap-1.5">
            <FileCode className="h-3.5 w-3.5 text-accent-text" />
            docker-compose.yml
          </span>
          <textarea
            required
            rows={10}
            spellCheck={false}
            value={composeContent}
            onChange={(e) => onComposeContentChange(e.target.value)}
            onKeyDown={(e) => {
              if (e.key !== "Tab" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey) return;
              e.preventDefault();
              const editor = e.currentTarget;
              const { selectionStart, selectionEnd } = editor;
              onComposeContentChange(
                editor.value.slice(0, selectionStart) + "  " + editor.value.slice(selectionEnd)
              );
              requestAnimationFrame(() =>
                editor.setSelectionRange(selectionStart + 2, selectionStart + 2)
              );
            }}
            placeholder={"services:\n  web:\n    image: nginx:alpine"}
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-xs text-primary placeholder-muted focus:border-accent focus:outline-none"
          />
        </label>
      )}

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        {deploymentMode === "Dockerfile" && (
          <div>
            <div className="mb-1 flex items-center justify-between gap-2">
              <label className="block text-xs font-medium text-secondary">Dockerfile Path</label>
              {onOpenDocs && (
                <button
                  type="button"
                  onClick={() => onOpenDocs("deployment-guide")}
                  className="inline-flex items-center gap-1 text-[11px] font-medium text-accent-text transition hover:underline cursor-pointer"
                >
                  <BookOpen className="h-3 w-3" />
                  Need a Dockerfile?
                </button>
              )}
            </div>
            <input
              type="text"
              name="dockerfile_path"
              autoComplete="off"
              required
              value={dockerfilePath}
              onChange={(e) => onDockerfilePathChange(e.target.value)}
              placeholder="Dockerfile"
              className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
          </div>
        )}
        {deploymentMode === "GitCompose" && (
          <label className="block text-xs font-medium text-secondary">
            Compose File Path
            <input
              value={composeFilePath}
              onChange={(e) => onComposeFilePathChange(e.target.value)}
              placeholder="docker-compose.yml"
              maxLength={255}
              className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
          </label>
        )}
        {isCompose && (
          <label className="block text-xs font-medium text-secondary">
            Target Service Name
            <input
              value={targetServiceName}
              onChange={(e) => onTargetServiceNameChange(e.target.value)}
              placeholder="web"
              required={Boolean(domain.trim())}
              maxLength={128}
              aria-describedby="compose-target-help"
              className="mt-1 w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
            />
            <span id="compose-target-help" className="mt-1 block text-[11px] text-muted">
              Required for domain routing.
            </span>
          </label>
        )}
        <div>
          <label className="mb-1 block text-xs font-medium text-secondary">
            Container Port (optional)
          </label>
          <input
            type="number"
            min={1}
            max={65535}
            value={containerPort}
            onChange={(e) => onContainerPortChange(e.target.value)}
            placeholder="Auto-detect from Dockerfile (fallback: 8080)"
            aria-describedby="container-port-help"
            className="w-full rounded-lg border border-strong bg-input px-3 py-2 font-mono text-sm text-primary placeholder-muted focus:border-accent focus:outline-none"
          />
          <p id="container-port-help" className="mt-1 text-[11px] text-muted">
            Internal port your app listens on inside the container (e.g. 80 for Nginx, 3000 for Node, 8080 for .NET). Leave empty to auto-detect.
          </p>
        </div>
      </div>
    </>
  );
}