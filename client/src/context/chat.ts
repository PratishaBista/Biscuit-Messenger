import { createContext, useContext } from "react";
import type { ChatMessage, Contact } from "../types/chat";
import type { ChatState } from "./chatReducer";

export interface ChatContextType {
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
