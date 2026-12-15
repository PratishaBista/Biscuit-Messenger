/** Shapes exchanged with ChatHub (camelCase JSON). Keep in sync with API/DTOs. */

/** Any other user: everyone can message everyone, there is no contact request. */
export interface Contact {
    id: string;
    userName: string;
    profilePicture: string | null;
    /** Null while I hide my own status: then I can't see anyone else's either. False may also mean they hide it. */
    isOnline: boolean | null;
    /** Messages from this contact that the current user hasn't read. */
    unreadCount: number;
    /** Blocked by me. If they blocked me, the server doesn't say: they only look offline. */
    isBlocked: boolean;
}

export interface ServerMessage {
    id: number;
    clientMessageId: string;
    senderId: string;
    receiverId: string;
    content: string;
    /** ISO-8601, UTC. */
    createdDate: string;
    isRead: boolean;
}

export interface MessagePage {
    /** Oldest → newest. */
    items: ServerMessage[];
    /** Opaque cursor for the next page of older messages; null when there are none. */
    nextCursor: string | null;
}

/**
 * sending: not yet acknowledged by the server (in flight, or queued while offline).
 * sent: stored by the server.
 * failed: the server rejected it; the user can retry.
 */
export type DeliveryStatus = "sending" | "sent" | "failed";

/** A message as the UI holds it: a server message, or an optimistic local copy (id null) awaiting acknowledgement. */
export interface ChatMessage extends Omit<ServerMessage, "id"> {
    id: number | null;
    status: DeliveryStatus;
    error?: string;
}

export type ConnectionStatus = "connecting" | "connected" | "reconnecting" | "disconnected";

/** Mirrors Message.MaxContentLength on the server. */
export const MAX_MESSAGE_LENGTH = 4000;
