import * as signalR from "@microsoft/signalr";
import type { TerminalChunk } from "./types";

export interface StreamHandle {
  stop: () => Promise<void>;
}

export interface StreamCallbacks {
  onChunk: (chunk: TerminalChunk) => void;
  onComplete: () => void;
  onError: (error: string) => void;
}

function startStream(
  methodName: string,
  args: unknown[],
  callbacks: StreamCallbacks
): StreamHandle {
  const connection = new signalR.HubConnectionBuilder()
    .withUrl("/hubs/terminal", { withCredentials: true })
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  let subscription: signalR.ISubscription<TerminalChunk> | null = null;
  let stopped = false;

  const stop = async () => {
    if (stopped) return;
    stopped = true;
    try {
      subscription?.dispose();
    } catch {
      // ignore
    }
    subscription = null;
    try {
      if (connection.state !== signalR.HubConnectionState.Disconnected) {
        await connection.stop();
      }
    } catch {
      // ignore
    }
  };

  void (async () => {
    try {
      await connection.start();
      if (stopped) {
        if (connection.state !== signalR.HubConnectionState.Disconnected) {
          await connection.stop().catch(() => {});
        }
        return;
      }

      subscription = connection.stream<TerminalChunk>(methodName, ...args).subscribe({
        next: (chunk) => {
          if (!stopped) {
            callbacks.onChunk(chunk);
          }
        },
        complete: () => {
          if (!stopped) {
            callbacks.onComplete();
          }
          void stop();
        },
        error: (err) => {
          if (!stopped) {
            callbacks.onError(err instanceof Error ? err.message : String(err));
          }
          void stop();
        },
      });
    } catch (err) {
      if (!stopped) {
        callbacks.onError(err instanceof Error ? err.message : String(err));
      }
      await stop();
    }
  })();

  return { stop };
}

export const terminalHub = {
  streamDockerInstall: (serverId: string, callbacks: StreamCallbacks) =>
    startStream("StreamDockerInstall", [serverId], callbacks),

  streamDockerUninstall: (
    serverId: string,
    wipeData: boolean,
    callbacks: StreamCallbacks
  ) => startStream("StreamDockerUninstall", [serverId, wipeData], callbacks),

  streamContainerLogs: (
    serverId: string,
    containerId: string,
    tail: number,
    callbacks: StreamCallbacks
  ) => startStream("StreamContainerLogs", [serverId, containerId, tail], callbacks),

  streamAppStackLogs: (
    serverId: string,
    appId: string,
    tail: number,
    callbacks: StreamCallbacks
  ) => startStream("StreamAppStackLogs", [serverId, appId, tail], callbacks),

  streamDeployService: (
    serverId: string,
    serviceType: string,
    instanceName: string,
    parameters: Record<string, string>,
    callbacks: StreamCallbacks
  ) =>
    startStream(
      "StreamDeployService",
      [serverId, serviceType, instanceName, parameters],
      callbacks
    ),

  streamRollbackApp: (
    serverId: string,
    appId: string,
    callbacks: StreamCallbacks
  ) => startStream("StreamRollbackApp", [serverId, appId], callbacks),
};
