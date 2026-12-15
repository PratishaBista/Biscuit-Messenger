import { useMemo, useState } from "react";
import { useChat } from "../../context/chat";
import { cn } from "../../lib/utils";
import { UserAvatar } from "../ui/UserAvatar";
import { describeStatus } from "../../lib/format";
import { PresenceDot } from "./PresenceDot";

export function ContactList({ className }: { className?: string }) {
    const { state, selectContact } = useChat();
    const [query, setQuery] = useState("");

    const contacts = useMemo(() => {
        const q = query.trim().toLowerCase();
        const matches = state.contacts.filter((c) => c.userName.toLowerCase().includes(q));
        return matches.sort((a, b) => Number(a.isBlocked) - Number(b.isBlocked)); // blocked people last
    }, [state.contacts, query]);

    const hidingStatus = state.contacts.some((c) => c.isOnline === null);
    const onlineCount = state.contacts.filter((c) => c.isOnline).length;

    return (
        <aside className={cn("bevel-inset flex-col min-h-0", className)} aria-label="People">
            <div className="flex items-center justify-between px-3 py-2 border-b-2 border-border bg-surface font-small-pixel text-[10px] uppercase">
                <span>People</span>
                <span className="text-text-muted">{hidingStatus ? "You're hidden" : `${onlineCount} online`}</span>
            </div>

            <div className="p-2 border-b border-border/40">
                <input
                    type="search"
                    value={query}
                    onChange={(e) => setQuery(e.target.value)}
                    placeholder="Search..."
                    aria-label="Search people"
                    className="input-field text-lg py-1"
                />
            </div>

            <ul className="flex-1 overflow-y-auto">
                {!state.contactsLoaded && (
                    <li className="px-3 py-4 text-text-muted">Loading...</li>
                )}
                {state.contactsLoaded && state.contacts.length === 0 && (
                    <li className="px-3 py-4 text-text-muted">Nobody else has joined yet.</li>
                )}
                {state.contactsLoaded && state.contacts.length > 0 && contacts.length === 0 && (
                    <li className="px-3 py-4 text-text-muted">No matches.</li>
                )}

                {contacts.map((contact) => {
                    const active = contact.id === state.activeId;
                    const typing = state.typing[contact.id];
                    const showBadge = contact.unreadCount > 0 && !active;

                    return (
                        <li key={contact.id}>
                            <button
                                type="button"
                                onClick={() => selectContact(contact.id)}
                                aria-current={active ? "true" : undefined}
                                className={cn(
                                    "w-full flex items-center gap-3 px-3 py-2 text-left border-b border-border/20",
                                    active ? "bg-brand" : "hover:bg-brand/30",
                                )}
                            >
                                <div className={cn("relative shrink-0", contact.isBlocked && "opacity-40")}>
                                    <UserAvatar name={contact.userName} src={contact.profilePicture} size={36} />
                                    <PresenceDot online={contact.isOnline} className="absolute -bottom-1 -right-1" />
                                </div>

                                <div className="min-w-0 flex-1 leading-tight">
                                    <p className={cn("truncate", showBadge && "font-bold")}>
                                        {contact.userName}
                                    </p>
                                    <p className={cn("truncate text-base", typing ? "text-text-main italic" : "text-text-muted")}>
                                        {typing ? "typing..." : describeStatus(contact)}
                                    </p>
                                </div>

                                {showBadge && (
                                    <span
                                        className="shrink-0 min-w-6 px-1 py-0.5 text-center font-small-pixel text-[10px] bg-danger text-white border border-black/60"
                                        aria-label={`${contact.unreadCount} unread`}
                                    >
                                        {contact.unreadCount > 99 ? "99+" : contact.unreadCount}
                                    </span>
                                )}
                            </button>
                        </li>
                    );
                })}
            </ul>
        </aside>
    );
}
