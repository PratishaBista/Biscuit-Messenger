import { useState } from "react";
import { Ban } from "lucide-react";
import { useChat } from "../../context/chat";
import type { Contact } from "../../types/chat";

/** Blocks or unblocks, depending on the current state. `compact` shows only the icon. */
export function BlockButton({ contact, compact }: { contact: Contact; compact?: boolean }) {
    const { state, setBlocked } = useChat();
    const [status, setStatus] = useState<"idle" | "busy" | "failed">("idle");
    const label = contact.isBlocked ? "Unblock" : "Block";

    const toggle = async () => {
        setStatus("busy");
        try {
            await setBlocked(contact.id, !contact.isBlocked);
            setStatus("idle");
        } catch {
            setStatus("failed");
        }
    };

    return (
        <button
            type="button"
            onClick={() => void toggle()}
            disabled={status === "busy" || state.connection !== "connected"}
            aria-label={`${label} ${contact.userName}`}
            title={status === "failed" ? `Couldn't ${label.toLowerCase()}. Try again.` : `${label} ${contact.userName}`}
            className="btn px-2 py-1.5 shrink-0 disabled:opacity-40"
        >
            {compact ? <Ban size={16} className={status === "failed" ? "text-danger" : undefined} aria-hidden /> : status === "failed" ? "Failed, retry" : label}
        </button>
    );
}
