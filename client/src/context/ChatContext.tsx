import { useCallback, useEffect, useLayoutEffect, useMemo, useReducer, useRef, type ReactNode } from "react";
import { HubConnectionState, type HubConnection } from "@microsoft/signalr";
import { isAxiosError } from "axios";
import { api } from "../services/api";
import { createChatConnection, getHubErrorMessage } from "../services/chatHub";
import { useDocumentVisible } from "../hooks/useDocumentVisible";
import { newId } from "../lib/ids";
import { MAX_MESSAGE_LENGTH, type ChatMessage, type Contact, type MessagePage, type ServerMessage } from "../types/chat";
import { useAuth } from "./auth";
import { CALL_EVENTS, ChatContext, type CallEventListener, type ChatContextType, type HubApi } from "./chat";
import { chatReducer, createInitialState } from "./chatReducer";

const TYPING_SEND_INTERVAL_MS = 2_500;
const TYPING_DISPLAY_MS = 4_000;
const START_RETRY_DELAYS_MS = [2_000, 5_000, 10_000, 20_000];

/** A failed connection attempt may mean the session is over; that should log the user out, not retry forever. */
async function isSessionExpired(): Promise<boolean> {
    try {
        await api.get("/account/me");
        return false;
    } catch (err) {
        return isAxiosError(err) && err.response?.status === 401;
    }
}

/**
 * Owns the SignalR connection for the signed-in user and the chat state built from it.
 *
 * - Hub events only dispatch; all state logic lives in chatReducer.
 * - After every (re)connect it resyncs: contacts and unread counts, the open conversation, and queued sends.
 * - Sends are optimistic and carry a client-generated id, so retrying after a dropped connection is safe.
 */
export function ChatProvider({ children }: { children: ReactNode }) {
    const { user, sessionEnded } = useAuth();
    const [state, dispatch] = useReducer(chatReducer, user!.id, createInitialState);
    const visible = useDocumentVisible();

    const connectionRef = useRef<HubConnection | null>(null);
    // Latest state for event handlers and async callbacks, which must not capture a stale render.
    const stateRef = useRef(state);
    useLayoutEffect(() => {
        stateRef.current = state;
    });

    const sendsInFlight = useRef(new Set<string>());
    const olderInFlight = useRef(new Set<string>());
    const typingTimers = useRef(new Map<string, ReturnType<typeof setTimeout>>());
    const lastTypingSentAt = useRef(0);
    const callListeners = useRef(new Set<CallEventListener>());

    const getConnected = useCallback(() => {
        const connection = connectionRef.current;
        return connection?.state === HubConnectionState.Connected ? connection : null;
    }, []);

    const refreshContacts = useCallback(async () => {
        const connection = getConnected();
        if (!connection) return;
        try {
            dispatch({ type: "contactsLoaded", contacts: await connection.invoke<Contact[]>("GetUsers") });
        } catch {
            // Retried on the next reconnect; the list keeps its last known state.
        }
    }, [getConnected]);

    const loadLatest = useCallback(async (userId: string) => {
        const connection = getConnected();
        if (!connection) return; // loaded by the resync once connected

        const status = stateRef.current.conversations[userId]?.status;
        if (status !== "loaded" && status !== "stale") dispatch({ type: "historyLoading", userId });

        try {
            const page = await connection.invoke<MessagePage>("LoadMessages", userId, null);
            dispatch({ type: "historyLoaded", userId, page, older: false });
        } catch (err) {
            dispatch({ type: "historyFailed", userId, older: false, error: getHubErrorMessage(err, "Couldn't load messages.") });
        }
    }, [getConnected]);

    const deliver = useCallback(async (message: ChatMessage) => {
        const connection = getConnected();
        // Offline: the message stays "sending" and is flushed after the next (re)connect.
        if (!connection || sendsInFlight.current.has(message.clientMessageId)) return;

        sendsInFlight.current.add(message.clientMessageId);
        try {
            const stored = await connection.invoke<ServerMessage>("SendMessage", {
                receiverId: message.receiverId,
                content: message.content,
                clientMessageId: message.clientMessageId,
            });
            dispatch({ type: "messageReceived", message: stored });
        } catch (err) {
            // If the connection dropped mid-send, leave it queued: the retry is idempotent on the server.
            if (connection.state === HubConnectionState.Connected) {
                dispatch({
                    type: "sendFailed",
                    userId: message.receiverId,
                    clientMessageId: message.clientMessageId,
                    error: getHubErrorMessage(err, "Not sent."),
                });
            }
        } finally {
            sendsInFlight.current.delete(message.clientMessageId);
        }
    }, [getConnected]);

    const flushQueuedSends = useCallback(() => {
        for (const conversation of Object.values(stateRef.current.conversations)) {
            for (const m of conversation.messages) {
                if (m.id === null && m.status === "sending") void deliver(m);
            }
        }
    }, [deliver]);

    const resync = useCallback(async () => {
        await refreshContacts();
        const activeId = stateRef.current.activeId;
        if (activeId) await loadLatest(activeId);
        flushQueuedSends();
    }, [refreshContacts, loadLatest, flushQueuedSends]);

    // ---------- Connection lifecycle ----------
    useEffect(() => {
        const connection = createChatConnection();
        connectionRef.current = connection;
        const timers = typingTimers.current;

        let disposed = false;
        let startAttempt = 0;
        let startTimer: ReturnType<typeof setTimeout> | undefined;

        const isKnownContact = (userId: string) => stateRef.current.contacts.some((c) => c.id === userId);

        connection.on("UserOnline", (userId: string) => {
            // Someone who registered after the list was loaded.
            if (isKnownContact(userId)) dispatch({ type: "presence", userId, isOnline: true });
            else void refreshContacts();
        });
        connection.on("UserOffline", (userId: string) => dispatch({ type: "presence", userId, isOnline: false }));

        // I changed whether I show my online status, so what I may see changed too.
        connection.on("UsersChanged", () => void refreshContacts());

        connection.on("BlockChanged", (userId: string, isBlocked: boolean) => {
            dispatch({ type: "blockChanged", userId, isBlocked });
            if (!isBlocked) void refreshContacts(); // unread messages from before the block count again
        });

        connection.on("ReceiveNewMessage", (message: ServerMessage) => {
            dispatch({ type: "messageReceived", message });
            if (message.senderId !== stateRef.current.me && !isKnownContact(message.senderId)) void refreshContacts();
        });

        connection.on("MessagesRead", (readerId: string, otherUserId: string) =>
            dispatch({ type: "messagesRead", readerId, otherUserId }));

        connection.on("UserTyping", (userId: string) => {
            dispatch({ type: "typing", userId, isTyping: true });
            clearTimeout(timers.get(userId));
            timers.set(userId, setTimeout(() => {
                timers.delete(userId);
                dispatch({ type: "typing", userId, isTyping: false });
            }, TYPING_DISPLAY_MS));
        });

        for (const event of CALL_EVENTS) {
            connection.on(event, (...args: unknown[]) => callListeners.current.forEach((listener) => listener(event, args)));
        }

        connection.onreconnecting(() => dispatch({ type: "connection", status: "reconnecting" }));
        connection.onreconnected(() => {
            dispatch({ type: "connection", status: "connected" });
            void resync();
        });

        const start = async () => {
            dispatch({ type: "connection", status: "connecting" });
            try {
                await connection.start();
            } catch {
                if (disposed) return; // stopped during negotiation (unmount, or StrictMode's double effect)
                if (await isSessionExpired()) {
                    sessionEnded();
                    return;
                }
                dispatch({ type: "connection", status: "disconnected" });
                startTimer = setTimeout(start, START_RETRY_DELAYS_MS[startAttempt++] ?? 30_000);
                return;
            }
            if (disposed) return;
            startAttempt = 0;
            dispatch({ type: "connection", status: "connected" });
            void resync();
        };

        // Automatic reconnect only stops when the session has ended (start() then finds out and signs out), or if
        // the server closes the connection for good.
        connection.onclose(() => {
            if (disposed) return;
            dispatch({ type: "connection", status: "disconnected" });
            startTimer = setTimeout(start, START_RETRY_DELAYS_MS[startAttempt++] ?? 30_000);
        });

        void start();

        return () => {
            disposed = true;
            clearTimeout(startTimer);
            timers.forEach(clearTimeout);
            timers.clear();
            connectionRef.current = null;
            void connection.stop();
        };
    }, [sessionEnded, refreshContacts, resync]);

    // ---------- Read receipts ----------
    // The open conversation is read while this tab is visible: clear its badge and tell the server
    // (which sends the receipt to the contact and syncs this user's other tabs).
    const activeId = state.activeId;
    const activeUnread = state.contacts.find((c) => c.id === activeId)?.unreadCount ?? 0;
    const isConnected = state.connection === "connected";

    useEffect(() => {
        if (!activeId || activeUnread === 0 || !visible || !isConnected) return;
        dispatch({ type: "readLocally", userId: activeId });
        getConnected()?.invoke("MarkConversationRead", activeId).catch(() => {
            // The server's unread count is restored by GetUsers on the next resync.
        });
    }, [activeId, activeUnread, visible, isConnected, getConnected]);

    // ---------- Actions ----------
    const selectContact = useCallback((userId: string | null) => {
        dispatch({ type: "select", userId });
        if (!userId) return;
        const status = stateRef.current.conversations[userId]?.status;
        if (status !== "loaded" && status !== "loading") void loadLatest(userId);
    }, [loadLatest]);

    const reloadActive = useCallback(() => {
        const userId = stateRef.current.activeId;
        if (userId) void loadLatest(userId);
    }, [loadLatest]);

    const loadOlder = useCallback(async () => {
        const userId = stateRef.current.activeId;
        const conversation = userId ? stateRef.current.conversations[userId] : undefined;
        const connection = getConnected();
        if (!userId || !conversation?.nextCursor || conversation.status !== "loaded" || !connection) return;
        if (olderInFlight.current.has(userId)) return;

        olderInFlight.current.add(userId);
        dispatch({ type: "olderLoading", userId });
        try {
            const page = await connection.invoke<MessagePage>("LoadMessages", userId, conversation.nextCursor);
            dispatch({ type: "historyLoaded", userId, page, older: true });
        } catch (err) {
            dispatch({ type: "historyFailed", userId, older: true, error: getHubErrorMessage(err, "Couldn't load older messages.") });
        } finally {
            olderInFlight.current.delete(userId);
        }
    }, [getConnected]);

    const sendMessage = useCallback((text: string) => {
        const content = text.trim();
        const receiverId = stateRef.current.activeId;
        if (!content || !receiverId || content.length > MAX_MESSAGE_LENGTH) return false;

        const message: ChatMessage = {
            id: null,
            clientMessageId: newId(),
            senderId: stateRef.current.me,
            receiverId,
            content,
            createdDate: new Date().toISOString(),
            isRead: false,
            status: "sending",
        };
        dispatch({ type: "sendStarted", message });
        lastTypingSentAt.current = 0; // the next keystroke may signal typing again straight away
        void deliver(message);
        return true;
    }, [deliver]);

    const retryMessage = useCallback((message: ChatMessage) => {
        dispatch({ type: "sendRetried", userId: message.receiverId, clientMessageId: message.clientMessageId });
        void deliver({ ...message, status: "sending" });
    }, [deliver]);

    const setBlocked = useCallback(async (userId: string, blocked: boolean) => {
        const connection = getConnected();
        if (!connection) throw new Error("Not connected.");
        await connection.invoke(blocked ? "BlockUser" : "UnblockUser", userId); // answers with BlockChanged, to every tab
    }, [getConnected]);

    const notifyTyping = useCallback(() => {
        const userId = stateRef.current.activeId;
        const now = Date.now();
        if (!userId || now - lastTypingSentAt.current < TYPING_SEND_INTERVAL_MS) return;

        const connection = getConnected();
        if (!connection) return;
        lastTypingSentAt.current = now;
        connection.send("NotifyTyping", userId).catch(() => {
            // Best effort: a missed typing hint doesn't matter.
        });
    }, [getConnected]);

    const hub = useMemo<HubApi>(() => ({
        invoke: <T,>(method: string, ...args: unknown[]) => {
            const connection = getConnected();
            return connection ? connection.invoke<T>(method, ...args) : Promise.reject(new Error("Not connected."));
        },
        subscribe: (listener) => {
            callListeners.current.add(listener);
            return () => callListeners.current.delete(listener);
        },
    }), [getConnected]);

    const activeContact = useMemo(
        () => state.contacts.find((c) => c.id === state.activeId) ?? null,
        [state.contacts, state.activeId],
    );

    const value = useMemo<ChatContextType>(() => ({
        hub,
        state,
        activeContact,
        selectContact,
        loadOlder: () => void loadOlder(),
        reloadActive,
        sendMessage,
        retryMessage,
        setBlocked,
        notifyTyping,
    }), [hub, state, activeContact, selectContact, loadOlder, reloadActive, sendMessage, retryMessage, setBlocked, notifyTyping]);

    return <ChatContext.Provider value={value}>{children}</ChatContext.Provider>;
}
