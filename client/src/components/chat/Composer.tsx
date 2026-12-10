import { useLayoutEffect, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { Send } from "lucide-react";
import { useChat } from "../../context/chat";
import { MAX_MESSAGE_LENGTH } from "../../types/chat";

const MAX_HEIGHT_PX = 160;
const COUNTER_FROM = MAX_MESSAGE_LENGTH - 500;

/** Mount with key={contactId} so each conversation starts with an empty draft. */
export function Composer() {
    const { sendMessage, notifyTyping } = useChat();
    const [text, setText] = useState("");
    const inputRef = useRef<HTMLTextAreaElement>(null);

    // Grow with the content up to a few lines, then scroll.
    useLayoutEffect(() => {
        const el = inputRef.current;
        if (!el) return;
        el.style.height = "auto";
        el.style.height = `${Math.min(el.scrollHeight, MAX_HEIGHT_PX)}px`;
    }, [text]);

    const submit = () => {
        if (sendMessage(text)) setText("");
        inputRef.current?.focus();
    };

    const onSubmit = (e: FormEvent) => {
        e.preventDefault();
        submit();
    };

    // Enter sends, Shift+Enter adds a line. Ignore Enter while an IME is composing.
    const onKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
        if (e.key === "Enter" && !e.shiftKey && !e.nativeEvent.isComposing) {
            e.preventDefault();
            submit();
        }
    };

    return (
        <form onSubmit={onSubmit} className="flex flex-col gap-1 p-2 border-t-2 border-border bg-surface">
            <div className="flex items-end gap-2">
                <textarea
                    ref={inputRef}
                    rows={1}
                    value={text}
                    onChange={(e) => {
                        setText(e.target.value);
                        if (e.target.value.trim()) notifyTyping();
                    }}
                    onKeyDown={onKeyDown}
                    maxLength={MAX_MESSAGE_LENGTH}
                    placeholder="Type a message..."
                    aria-label="Message"
                    className="input-field resize-none text-lg py-1.5 leading-tight"
                    autoFocus={window.matchMedia("(min-width: 768px)").matches}
                />
                <button
                    type="submit"
                    disabled={!text.trim()}
                    className="btn btn-primary h-10 shrink-0 flex items-center gap-2 disabled:opacity-50"
                >
                    <Send size={14} aria-hidden />
                    <span className="hidden sm:inline">Send</span>
                </button>
            </div>
            {text.length >= COUNTER_FROM && (
                <p className="font-small-pixel text-[10px] text-text-muted text-right">
                    {text.length} / {MAX_MESSAGE_LENGTH}
                </p>
            )}
        </form>
    );
}
