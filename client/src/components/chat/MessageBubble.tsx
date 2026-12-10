import { AlertTriangle, Check, CheckCheck, Clock } from "lucide-react";
import type { ChatMessage } from "../../types/chat";
import { formatTime } from "../../lib/format";
import { cn } from "../../lib/utils";

interface MessageBubbleProps {
    message: ChatMessage;
    mine: boolean;
    onRetry: (message: ChatMessage) => void;
}

function DeliveryIcon({ message }: { message: ChatMessage }) {
    if (message.status === "sending") return <Clock size={12} aria-label="Sending" />;
    if (message.status === "failed") return <AlertTriangle size={12} aria-label="Not sent" />;
    return message.isRead
        ? <CheckCheck size={14} aria-label="Read" />
        : <Check size={14} aria-label="Delivered" />;
}

export function MessageBubble({ message, mine, onRetry }: MessageBubbleProps) {
    const failed = message.status === "failed";

    return (
        <div className={cn("flex flex-col", mine ? "items-end" : "items-start")}>
            <div
                className={cn(
                    "max-w-[85%] md:max-w-[70%] px-3 py-1.5 border-2 shadow-[2px_2px_0_0_rgba(0,0,0,0.2)]",
                    "whitespace-pre-wrap break-words leading-tight",
                    mine ? "bg-brand border-black/70" : "bg-surface border-border",
                    message.status === "sending" && "opacity-70",
                    failed && "border-danger",
                )}
            >
                {message.content}
                <span className="flex items-center justify-end gap-1 mt-0.5 font-small-pixel text-[9px] text-text-muted">
                    {formatTime(message.createdDate)}
                    {mine && <DeliveryIcon message={message} />}
                </span>
            </div>

            {failed && (
                <p className="mt-1 font-small-pixel text-[10px] text-danger uppercase">
                    {message.error ?? "Not sent."}{" "}
                    <button type="button" onClick={() => onRetry(message)} className="underline decoration-dotted">
                        Retry
                    </button>
                </p>
            )}
        </div>
    );
}
