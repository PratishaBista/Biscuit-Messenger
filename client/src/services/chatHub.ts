import { HubConnectionBuilder, LogLevel, type HubConnection, type IRetryPolicy } from "@microsoft/signalr";

/**
 * Back off quickly at first, then keep trying every 30 s: the UI shows the state meanwhile. Stops only when the
 * server answers 401, because retrying can't bring back a session that has ended.
 */
const reconnectPolicy: IRetryPolicy = {
    nextRetryDelayInMilliseconds: ({ previousRetryCount, retryReason }) =>
        // SignalR wraps the negotiation error and keeps the status code only in its message.
        retryReason?.message.includes("Status code '401'")
            ? null
            : [0, 2_000, 5_000, 10_000, 20_000][previousRetryCount] ?? 30_000,
};

export function createChatConnection(): HubConnection {
    return new HubConnectionBuilder()
        .withUrl("/hubs/chat") // same origin: the browser sends the session cookie
        .withAutomaticReconnect(reconnectPolicy)
        .configureLogging(import.meta.env.DEV ? LogLevel.Information : LogLevel.Warning)
        .build();
}

/**
 * The user-facing part of a hub invocation error. The server's HubException text arrives as
 * "An unexpected error occurred invoking 'X' on the server. HubException: <message>".
 */
export function getHubErrorMessage(err: unknown, fallback = "Something went wrong."): string {
    if (err instanceof Error) {
        const marker = "HubException: ";
        const at = err.message.indexOf(marker);
        if (at >= 0) return err.message.slice(at + marker.length);
    }
    return fallback;
}
