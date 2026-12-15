import { createContext, useContext } from "react";
import type { ChatMessage, Contact } from "../types/chat";
import type { ChatState } from "./chatReducer";

/** Server → client events the call feature listens to. */
export const CALL_EVENTS = ["IncomingCall", "CallAccepted", "CallEnded", "ReceiveOffer", "ReceiveAnswer", "ReceiveIceCandidate"] as const;
export type CallEvent = (typeof CALL_EVENTS)[number];
export type CallEventListener = (event: CallEvent, args: unknown[]) => void;

/** The shared hub connection, for features built on top of chat (calls). */
export interface HubApi {
    /** Rejects if not connected. */
    invoke: <T = void>(method: string, ...args: unknown[]) => Promise<T>;
    /** Listen to CALL_EVENTS. Returns an unsubscribe function. */
    subscribe: (listener: CallEventListener) => () => void;
}

export interface ChatContextType {
    hub: HubApi;
    state: ChatState;
    activeContact: Contact | null;
    /** Open a conversation (null closes it, e.g. "back" on mobile). */
    selectContact: (userId: string | null) => void;
    /** Load the page of messages before the oldest one shown. */
    loadOlder: () => void;
    /** Reload the open conversation after a failed load. */
    reloadActive: () => void;
    /** Sends to the open conversation. Returns false if there was nothing to send. Queued while offline. */
    sendMessage: (content: string) => boolean;
    retryMessage: (message: ChatMessage) => void;
    /** Cuts (or restores) contact in both directions. Rejects if the server couldn't be reached. */
    setBlocked: (userId: string, blocked: boolean) => Promise<void>;
    /** Call on input in the composer; throttled. */
    notifyTyping: () => void;
}

export const ChatContext = createContext<ChatContextType | undefined>(undefined);

export function useChat() {
    const context = useContext(ChatContext);
    if (!context) {
        throw new Error("useChat must be used within a ChatProvider");
    }
    return context;
}
