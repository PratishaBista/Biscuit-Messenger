import { useAuth } from "../../context/AuthContext";
import { UserAvatar } from "../../components/ui/UserAvatar";
import { Layout } from "../../layout/Layout";

export default function Chat() {
    const { user, logout } = useAuth();

    return (
        <Layout>
            <div className="flex flex-col h-[70vh] text-text-main font-pixel">
                <header className="bevel-inset p-4 flex justify-between items-center mb-6">
                    <div className="flex items-center gap-4">
                        <UserAvatar name={user?.userName || "User"} src={user?.profileImage} size={48} />
                        <div>
                            <p className="font-small-pixel font-bold text-sm uppercase">{user?.fullName}</p>
                            <p className="text-sm text-text-muted mt-1">ID: {user?.userName}</p>
                        </div>
                    </div>
                    <button
                        onClick={logout}
                        className="btn px-4 py-2"
                    >
                        [ LOGOUT ]
                    </button>
                </header>

                <div className="flex-1 bevel-inset p-8 flex flex-col items-center justify-center text-center bg-white">
                    <h1 className="text-xl mb-6">COMMAND_WELCOME.EXE</h1>
                    <p className="text-lg max-w-md">
                        System status: <span className="text-success font-bold">ONLINE</span><br />
                        Current user: <span className="bg-brand px-1">@{user?.userName}</span><br /><br />
                        The communication channel is being established. Please standby for incoming traffic.
                    </p>
                </div>
            </div>
        </Layout>
    );
}
