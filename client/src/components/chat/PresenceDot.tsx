import { cn } from "../../lib/utils";

export function PresenceDot({ online, className }: { online: boolean | null; className?: string }) {
    if (online === null) return null;
    return (
        <span
            className={cn("block w-3 h-3 border-2 border-white", online ? "bg-success" : "bg-border", className)}
            title={online ? "Online" : "Offline"}
        />
    );
}
