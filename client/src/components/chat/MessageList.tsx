import { Fragment, useEffect, useLayoutEffect, useRef } from "react";
import type { Conversation } from "../../context/chatReducer";
import type { ChatMessage } from "../../types/chat";
import { formatDay, isSameDay } from "../../lib/format";
import { MessageBubble } from "./MessageBubble";

interface MessageListProps {
    contactId: string;
    me: string;
    conversation: Conversation;
    connected: boolean;
    typingName: string | null;
    onLoadOlder: () => void;
    onReload: () => void;
    onRetry: (message: ChatMessage) => void;
}

const NEAR_BOTTOM_PX = 80;
const LOAD_OLDER_THRESHOLD_PX = 120;

export function MessageList({ contactId, me, conversation, connected, typingName, onLoadOlder, onReload, onRetry }: MessageListProps) {
    const { messages, status, nextCursor, loadingOlder } = conversation;

    const scrollRef = useRef<HTMLDivElement>(null);
    const nearBottom = useRef(true);
    const snapshot = useRef({ contactId: "", first: undefined as string | undefined, last: undefined as string | undefined, scrollHeight: 0 });

    // Keep the view anchored: jump to the bottom on open, follow new messages only if the user was already at
    // the bottom (or sent it), and keep the visible message in place when an older page is prepended.
    useLayoutEffect(() => {
        const el = scrollRef.current;
        if (!el) return;

        const prev = snapshot.current;
        const first = messages[0]?.clientMessageId;
        const last = messages.at(-1)?.clientMessageId;

        if (prev.contactId !== contactId) {
            el.scrollTop = el.scrollHeight;
            nearBottom.current = true;
        } else if (first !== prev.first && last === prev.last) {
            el.scrollTop += el.scrollHeight - prev.scrollHeight;
        } else if (last !== prev.last && (nearBottom.current || messages.at(-1)?.senderId === me)) {
            el.scrollTop = el.scrollHeight;
        }

        snapshot.current = { contactId, first, last, scrollHeight: el.scrollHeight };
    }, [contactId, messages, me]);

    useEffect(() => {
        const el = scrollRef.current;
        if (el && typingName && nearBottom.current) el.scrollTop = el.scrollHeight;
    }, [typingName]);

    const onScroll = () => {
        const el = scrollRef.current;
        if (!el) return;
        nearBottom.current = el.scrollHeight - el.scrollTop - el.clientHeight < NEAR_BOTTOM_PX;
        if (el.scrollTop < LOAD_OLDER_THRESHOLD_PX && nextCursor && !loadingOlder) onLoadOlder();
    };

    const initialLoad = status === "idle" || status === "loading";

    return (
        <div
            ref={scrollRef}
            onScroll={onScroll}
            className="flex-1 min-h-0 overflow-y-auto px-3 py-3 space-y-2 bg-white"
            role="log"
            aria-live="polite"
            aria-busy={initialLoad || loadingOlder}
        >
            {initialLoad && (
                <p className="text-center text-text-muted py-8">{connected ? "Loading messages..." : "Waiting for connection..."}</p>
            )}

            {status === "error" && (
                <div className="flex flex-col items-center gap-3 py-8 text-center">
                    <p className="text-danger">{conversation.error ?? "Couldn't load messages."}</p>
                    <button type="button" onClick={onReload} className="btn" disabled={!connected}>Try again</button>
                </div>
            )}

            {nextCursor && (
                <div className="flex justify-center">
                    <button type="button" onClick={onLoadOlder} disabled={loadingOlder || !connected} className="btn disabled:opacity-50">
                        {loadingOlder ? "Loading..." : "Load older"}
                    </button>
                </div>
            )}

            {!initialLoad && status !== "error" && messages.length === 0 && (
                <p className="text-center text-text-muted py-8">No messages yet. Say hello!</p>
            )}

            {messages.map((message, i) => (
                <Fragment key={message.clientMessageId}>
                    {(i === 0 || !isSameDay(messages[i - 1].createdDate, message.createdDate)) && (
                        <div className="flex items-center gap-3 py-1 font-small-pixel text-[10px] uppercase text-text-muted" role="separator">
                            <span className="flex-1 border-t border-dotted border-border" />
                            {formatDay(message.createdDate)}
                            <span className="flex-1 border-t border-dotted border-border" />
                        </div>
                    )}
                    <MessageBubble message={message} mine={message.senderId === me} onRetry={onRetry} />
                </Fragment>
            ))}

            {typingName && <p className="text-text-muted italic">{typingName} is typing...</p>}
        </div>
    );
}
