import { HubConnectionBuilder, LogLevel, type HubConnection, type IRetryPolicy } from "@microsoft/signalr";
import { API_BASE_URL } from "./api";

/** Back off quickly at first, then keep trying every 30 s. Never gives up: the UI shows the state instead. */
const reconnectPolicy: IRetryPolicy = {
    nextRetryDelayInMilliseconds: ({ previousRetryCount }) =>
        [0, 2_000, 5_000, 10_000, 20_000][previousRetryCount] ?? 30_000,
};

export function createChatConnection(getToken: () => string | null): HubConnection {
    return new HubConnectionBuilder()
        // Browsers can't set headers on WebSockets, so the token travels as ?access_token= (accepted only on /hubs).
        .withUrl(`${API_BASE_URL}/hubs/chat`, { accessTokenFactory: () => getToken() ?? "" })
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
