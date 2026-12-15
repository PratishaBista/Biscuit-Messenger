import { Phone, Video } from "lucide-react";
import { useCall } from "../../context/call";
import { isBusy } from "../../context/callReducer";
import { useChat } from "../../context/chat";
import type { Contact } from "../../types/chat";

export function CallButtons({ contact }: { contact: Contact }) {
    const { state } = useChat();
    const { call, startCall } = useCall();

    // Calling someone who looks offline is allowed: they may be hiding their status, and only the server knows.
    const unavailable =
        state.connection !== "connected" ? "You're offline"
        : isBusy(call.phase) ? "You're already in a call"
        : contact.isBlocked ? `You blocked ${contact.userName}`
        : null;

    const peer = { id: contact.id, userName: contact.userName, profilePicture: contact.profilePicture };

    return (
        <div className="flex items-center gap-2 shrink-0">
            <button
                type="button"
                onClick={() => startCall(peer, "audio")}
                disabled={unavailable !== null}
                title={unavailable ?? "Voice call"}
                aria-label="Voice call"
                className="btn px-2 py-1.5 disabled:opacity-40"
            >
                <Phone size={16} aria-hidden />
            </button>
            <button
                type="button"
                onClick={() => startCall(peer, "video")}
                disabled={unavailable !== null}
                title={unavailable ?? "Video call"}
                aria-label="Video call"
                className="btn px-2 py-1.5 disabled:opacity-40"
            >
                <Video size={16} aria-hidden />
            </button>
        </div>
    );
}
