import { useState } from "react";
import { Link } from "react-router-dom";
import { LogOut, Settings as SettingsIcon } from "lucide-react";
import { useAuth } from "../../context/auth";
import { useChat } from "../../context/chat";
import { UserAvatar } from "../../components/ui/UserAvatar";
import { ConnectionIndicator } from "../../components/chat/ConnectionIndicator";
import { ContactList } from "../../components/chat/ContactList";
import { Conversation } from "../../components/chat/Conversation";
import { cn } from "../../lib/utils";

export default function Chat() {
    const { user, logout } = useAuth();
    const { state, activeContact } = useChat();
    const [logoutFailed, setLogoutFailed] = useState(false);

    const handleLogout = () => {
        setLogoutFailed(false);
        logout().catch(() => setLogoutFailed(true)); // on success this screen unmounts
    };

    return (
        <div className="flex flex-col gap-2 h-full text-text-main font-pixel">
            <header className="bevel-inset flex items-center justify-between gap-3 px-3 py-2 shrink-0">
                <div className="flex items-center gap-3 min-w-0">
                    <UserAvatar name={user?.userName || "User"} src={user?.profileImage} size={36} />
                    <p className="truncate min-w-0 font-small-pixel font-bold text-xs">{user?.userName}</p>
                </div>
                <div className="flex items-center gap-3 shrink-0">
                    {logoutFailed && <span role="alert" className="text-danger text-sm">Couldn't log out. Try again.</span>}
                    <ConnectionIndicator status={state.connection} />
                    <Link to="/settings" className="btn px-3 py-1.5" aria-label="Settings">
                        <SettingsIcon size={16} className="sm:hidden" aria-hidden />
                        <span className="hidden sm:inline">[ Settings ]</span>
                    </Link>
                    <button type="button" onClick={handleLogout} className="btn px-3 py-1.5" aria-label="Logout">
                        <LogOut size={16} className="sm:hidden" aria-hidden />
                        <span className="hidden sm:inline">[ Logout ]</span>
                    </button>
                </div>
            </header>

            {/* Two panes on desktop; on small screens, the list or the open conversation. */}
            <div className="flex flex-1 min-h-0 gap-2">
                <ContactList className={cn("w-full md:w-72 md:shrink-0 md:flex", activeContact ? "hidden" : "flex")} />

                <section className={cn("flex-1 min-w-0 min-h-0", activeContact ? "flex" : "hidden md:flex")}>
                    {activeContact ? (
                        <Conversation contact={activeContact} />
                    ) : (
                        <div className="bevel-inset flex-1 flex flex-col items-center justify-center gap-4 p-8 text-center">
                            <h1 className="text-xl">PICK_SOMEONE</h1>
                            <p className="text-text-muted max-w-sm">
                                You can message or call anyone on the list. Green means they're online right now.
                            </p>
                        </div>
                    )}
                </section>
            </div>
        </div>
    );
}
