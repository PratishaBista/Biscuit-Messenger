import { useState } from "react";
import { useAuth } from "../../context/auth";
import { useChat } from "../../context/chat";
import { ChatProvider } from "../../context/ChatContext";
import { CallProvider } from "../../context/CallContext";
import { CallOverlay } from "../../components/call/CallOverlay";
import { UserAvatar } from "../../components/ui/UserAvatar";
import { ConnectionIndicator } from "../../components/chat/ConnectionIndicator";
import { ContactList } from "../../components/chat/ContactList";
import { Conversation } from "../../components/chat/Conversation";
import { Layout } from "../../layout/Layout";
import { cn } from "../../lib/utils";

export default function Chat() {
    return (
        <Layout fill>
            <ChatProvider>
                <CallProvider>
                    <ChatScreen />
                    <CallOverlay />
                </CallProvider>
            </ChatProvider>
        </Layout>
    );
}

function ChatScreen() {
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
                    <div className="min-w-0 leading-tight">
                        <p className="truncate font-small-pixel font-bold text-xs uppercase">{user?.fullName || user?.userName}</p>
                        <p className="truncate text-base text-text-muted">@{user?.userName}</p>
                    </div>
                </div>
                <div className="flex items-center gap-3 shrink-0">
                    {logoutFailed && <span role="alert" className="text-danger text-sm">Couldn't log out. Try again.</span>}
                    <ConnectionIndicator status={state.connection} />
                    <button type="button" onClick={handleLogout} className="btn px-3 py-1.5">
                        [ Logout ]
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
                            <h1 className="text-xl">SELECT_A_CONTACT</h1>
                            <p className="text-text-muted max-w-sm">
                                Pick someone from the list to open a conversation. Green means they're online right now.
                            </p>
                        </div>
                    )}
                </section>
            </div>
        </div>
    );
}
