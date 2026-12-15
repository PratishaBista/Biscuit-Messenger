import type { ConnectionStatus } from "../../types/chat";
import { cn } from "../../lib/utils";

const labels: Record<ConnectionStatus, string> = {
    connected: "Connected",
    connecting: "Connecting...",
    reconnecting: "Reconnecting...",
    disconnected: "Offline",
};

export function ConnectionIndicator({ status }: { status: ConnectionStatus }) {
    return (
        <span className="flex items-center gap-2 font-small-pixel text-[10px] uppercase" role="status">
            <span
                className={cn(
                    "w-2.5 h-2.5 border border-black/60",
                    status === "connected" && "bg-success",
                    (status === "connecting" || status === "reconnecting") && "bg-[#FFD700] animate-pulse",
                    status === "disconnected" && "bg-danger",
                )}
            />
            {labels[status]}
        </span>
    );
}
