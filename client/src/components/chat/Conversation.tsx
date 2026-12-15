import { ArrowLeft } from "lucide-react";
import { BlockButton } from "./BlockButton";
import { useChat } from "../../context/chat";
import type { Conversation as ConversationState } from "../../context/chatReducer";
import { describeStatus } from "../../lib/format";
import type { Contact } from "../../types/chat";
import { UserAvatar } from "../ui/UserAvatar";
import { CallButtons } from "../call/CallButtons";
import { Composer } from "./Composer";
import { MessageList } from "./MessageList";
import { PresenceDot } from "./PresenceDot";

const notLoaded: ConversationState = { messages: [], nextCursor: null, status: "idle", loadingOlder: false };

export function Conversation({ contact }: { contact: Contact }) {
    const { state, selectContact, loadOlder, reloadActive, retryMessage } = useChat();
    const conversation = state.conversations[contact.id] ?? notLoaded;
    const typing = Boolean(state.typing[contact.id]);
    const name = contact.userName;
    const connected = state.connection === "connected";

    return (
        <div className="bevel-inset flex flex-col flex-1 min-w-0 min-h-0">
            <header className="flex items-center gap-3 px-3 py-2 border-b-2 border-border bg-surface">
                <button
                    type="button"
                    onClick={() => selectContact(null)}
                    className="btn px-2 md:hidden"
                    aria-label="Back to people"
                >
                    <ArrowLeft size={16} aria-hidden />
                </button>
                <div className="relative shrink-0">
                    <UserAvatar name={contact.userName} src={contact.profilePicture} size={36} />
                    <PresenceDot online={contact.isOnline} className="absolute -bottom-1 -right-1" />
                </div>
                <div className="min-w-0 leading-tight">
                    <p className="truncate">{name}</p>
                    <p className="truncate text-base text-text-muted">
                        {typing ? "typing..." : describeStatus(contact)}
                    </p>
                </div>
                <div className="ml-auto flex items-center gap-2 shrink-0">
                    {!contact.isBlocked && <BlockButton contact={contact} compact />}
                    <CallButtons contact={contact} />
                </div>
            </header>

            {!connected && (
                <div className="px-3 py-1 bg-[#FFD700]/50 border-b border-border font-small-pixel text-[10px] uppercase" role="status">
                    {state.connection === "disconnected" ? "Offline." : "Reconnecting..."} Messages you send will go out once the connection is back.
                </div>
            )}

            <MessageList
                contactId={contact.id}
                me={state.me}
                conversation={conversation}
                connected={connected}
                typingName={typing ? name : null}
                onLoadOlder={loadOlder}
                onReload={reloadActive}
                onRetry={retryMessage}
            />

            {contact.isBlocked ? (
                <div className="flex items-center justify-between gap-3 p-3 border-t-2 border-border bg-surface">
                    <p className="leading-tight">You blocked {name}. You can't message or call each other.</p>
                    <BlockButton contact={contact} />
                </div>
            ) : (
                <Composer key={contact.id} />
            )}
        </div>
    );
}
