import type { ChatMessage, ConnectionStatus, Contact, MessagePage, ServerMessage } from "../types/chat";

export interface Conversation {
    /** Sorted oldest → newest; unacknowledged local messages last. */
    messages: ChatMessage[];
    nextCursor: string | null;
    /** idle: never loaded. stale: loaded before a reconnect, so refresh it when next opened. */
    status: "idle" | "loading" | "loaded" | "stale" | "error";
    loadingOlder: boolean;
    error?: string;
}

export interface ChatState {
    me: string;
    connection: ConnectionStatus;
    contactsLoaded: boolean;
    contacts: Contact[];
    activeId: string | null;
    conversations: Record<string, Conversation>;
    /** Contacts currently typing to me. */
    typing: Record<string, true>;
}

export type ChatAction =
    | { type: "connection"; status: ConnectionStatus }
    | { type: "contactsLoaded"; contacts: Contact[] }
    | { type: "presence"; userId: string; isOnline: boolean }
    | { type: "blockChanged"; userId: string; isBlocked: boolean }
    | { type: "select"; userId: string | null }
    | { type: "historyLoading"; userId: string }
    | { type: "historyLoaded"; userId: string; page: MessagePage; older: boolean }
    | { type: "historyFailed"; userId: string; error: string; older: boolean }
    | { type: "olderLoading"; userId: string }
    | { type: "messageReceived"; message: ServerMessage }
    | { type: "sendStarted"; message: ChatMessage }
    | { type: "sendFailed"; userId: string; clientMessageId: string; error: string }
    | { type: "sendRetried"; userId: string; clientMessageId: string }
    | { type: "readLocally"; userId: string }
    | { type: "messagesRead"; readerId: string; otherUserId: string }
    | { type: "typing"; userId: string; isTyping: boolean };

export function createInitialState(me: string): ChatState {
    return {
        me,
        connection: "connecting",
        contactsLoaded: false,
        contacts: [],
        activeId: null,
        conversations: {},
        typing: {},
    };
}

const emptyConversation: Conversation = { messages: [], nextCursor: null, status: "idle", loadingOlder: false };

export function otherParty(me: string, m: { senderId: string; receiverId: string }): string {
    return m.senderId === me ? m.receiverId : m.senderId;
}

function toChatMessage(m: ServerMessage): ChatMessage {
    return { ...m, status: "sent" };
}

function compareMessages(a: ChatMessage, b: ChatMessage): number {
    // Unacknowledged messages have no server timestamp yet, so they always sort after stored ones.
    if ((a.id === null) !== (b.id === null)) return a.id === null ? 1 : -1;
    const byTime = Date.parse(a.createdDate) - Date.parse(b.createdDate);
    if (byTime !== 0) return byTime;
    return (a.id ?? 0) - (b.id ?? 0);
}

/**
 * Union by clientMessageId (unique per sender, so it identifies a message before and after the server
 * acknowledges it). A server copy replaces a local one; read state only ever moves from unread to read.
 */
function mergeMessages(existing: ChatMessage[], incoming: ChatMessage[]): ChatMessage[] {
    const byKey = new Map(existing.map((m) => [m.clientMessageId, m]));
    for (const m of incoming) {
        const current = byKey.get(m.clientMessageId);
        byKey.set(m.clientMessageId, current ? { ...m, isRead: m.isRead || current.isRead } : m);
    }
    return [...byKey.values()].sort(compareMessages);
}

function updateConversation(state: ChatState, userId: string, update: (c: Conversation) => Conversation): ChatState {
    const current = state.conversations[userId] ?? emptyConversation;
    return { ...state, conversations: { ...state.conversations, [userId]: update(current) } };
}

function updateContact(state: ChatState, userId: string, update: (c: Contact) => Contact): ChatState {
    return { ...state, contacts: state.contacts.map((c) => (c.id === userId ? update(c) : c)) };
}

function markRead(messages: ChatMessage[], senderId: string): ChatMessage[] {
    return messages.some((m) => m.senderId === senderId && !m.isRead)
        ? messages.map((m) => (m.senderId === senderId && !m.isRead ? { ...m, isRead: true } : m))
        : messages;
}

function withoutTyping(typing: ChatState["typing"], userId: string): ChatState["typing"] {
    if (!typing[userId]) return typing;
    const next = { ...typing };
    delete next[userId];
    return next;
}

export function chatReducer(state: ChatState, action: ChatAction): ChatState {
    switch (action.type) {
        case "connection": {
            if (action.status !== "reconnecting") return { ...state, connection: action.status };
            // Events may be missed while offline: conversations not on screen are refreshed when next opened.
            const conversations = Object.fromEntries(
                Object.entries(state.conversations).map(([id, c]) => [
                    id,
                    c.status === "loaded" && id !== state.activeId ? { ...c, status: "stale" as const } : c,
                ]),
            );
            return { ...state, connection: action.status, conversations, typing: {} };
        }

        case "contactsLoaded":
            return { ...state, contacts: action.contacts, contactsLoaded: true };

        case "presence":
            return {
                ...updateContact(state, action.userId, (c) => ({ ...c, isOnline: action.isOnline })),
                typing: action.isOnline ? state.typing : withoutTyping(state.typing, action.userId),
            };

        case "blockChanged":
            // Presence follows in its own events.
            return {
                ...updateContact(state, action.userId, (c) => ({ ...c, isBlocked: action.isBlocked, unreadCount: action.isBlocked ? 0 : c.unreadCount })),
                typing: withoutTyping(state.typing, action.userId),
            };

        case "select":
            return { ...state, activeId: action.userId };

        case "historyLoading":
            return updateConversation(state, action.userId, (c) => ({ ...c, status: "loading", error: undefined }));

        case "olderLoading":
            return updateConversation(state, action.userId, (c) => ({ ...c, loadingOlder: true }));

        case "historyLoaded":
            return updateConversation(state, action.userId, (c) => {
                const incoming = action.page.items.map(toChatMessage);

                if (action.older) {
                    return { ...c, messages: mergeMessages(c.messages, incoming), nextCursor: action.page.nextCursor, loadingOlder: false };
                }

                // Newest page. If it overlaps what we hold (or is the whole conversation), merging keeps the older
                // pages already loaded. Otherwise there is a gap (many messages arrived while offline): start over
                // from this page, keeping only unacknowledged local messages.
                const known = new Set(c.messages.map((m) => m.clientMessageId));
                const overlaps = action.page.nextCursor === null || incoming.some((m) => known.has(m.clientMessageId));
                const keepOlderPages = c.messages.some((m) => m.id !== null) && overlaps;

                return {
                    ...c,
                    status: "loaded",
                    messages: keepOlderPages
                        ? mergeMessages(c.messages, incoming)
                        : mergeMessages(c.messages.filter((m) => m.id === null), incoming),
                    nextCursor: keepOlderPages ? c.nextCursor : action.page.nextCursor,
                    error: undefined,
                };
            });

        case "historyFailed":
            return updateConversation(state, action.userId, (c) =>
                action.older ? { ...c, loadingOlder: false } : { ...c, status: "error", error: action.error },
            );

        case "messageReceived": {
            const m = action.message;
            const userId = otherParty(state.me, m);
            const conversation = state.conversations[userId];
            const alreadyHeld = conversation?.messages.some((x) => x.clientMessageId === m.clientMessageId && x.id !== null);

            let next = state;
            // A conversation never opened is loaded in full when it is opened; don't start a partial one.
            if (conversation && conversation.status !== "idle") {
                next = updateConversation(next, userId, (c) => ({ ...c, messages: mergeMessages(c.messages, [toChatMessage(m)]) }));
            }

            if (m.senderId !== state.me) {
                next = { ...next, typing: withoutTyping(next.typing, userId) };
                if (!alreadyHeld && !m.isRead) {
                    // Counted even for the open conversation; the provider marks it read while it is visible.
                    next = updateContact(next, userId, (c) => ({ ...c, unreadCount: c.unreadCount + 1 }));
                }
            }
            return next;
        }

        case "sendStarted":
            return updateConversation(state, action.message.receiverId, (c) => ({
                ...c,
                messages: mergeMessages(c.messages, [action.message]),
            }));

        case "sendFailed":
            return updateConversation(state, action.userId, (c) => ({
                ...c,
                messages: c.messages.map((m) =>
                    m.clientMessageId === action.clientMessageId && m.id === null ? { ...m, status: "failed", error: action.error } : m,
                ),
            }));

        case "sendRetried":
            return updateConversation(state, action.userId, (c) => ({
                ...c,
                messages: c.messages.map((m) =>
                    m.clientMessageId === action.clientMessageId && m.id === null ? { ...m, status: "sending", error: undefined } : m,
                ),
            }));

        case "readLocally":
        case "messagesRead": {
            // readLocally: this tab is marking `userId`'s messages read.
            // messagesRead(readerId, otherUserId): readerId read everything otherUserId sent them.
            const [readerId, senderId] =
                action.type === "readLocally" ? [state.me, action.userId] : [action.readerId, action.otherUserId];

            if (readerId === state.me) {
                // Me, in this tab or another one: clear the badge and mark their messages read.
                const next = updateContact(state, senderId, (c) => ({ ...c, unreadCount: 0 }));
                return state.conversations[senderId]
                    ? updateConversation(next, senderId, (c) => ({ ...c, messages: markRead(c.messages, senderId) }))
                    : next;
            }
            if (senderId === state.me && state.conversations[readerId]) {
                // Read receipt: the contact read what I sent them.
                return updateConversation(state, readerId, (c) => ({ ...c, messages: markRead(c.messages, state.me) }));
            }
            return state;
        }

        case "typing":
            return {
                ...state,
                typing: action.isTyping ? { ...state.typing, [action.userId]: true } : withoutTyping(state.typing, action.userId),
            };
    }
}
