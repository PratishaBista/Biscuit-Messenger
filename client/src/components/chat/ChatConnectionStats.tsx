import { useEffect, useState } from "react";
import { useChat } from "../../context/chat";
import { StatRow } from "../ui/StatRow";

const INTERVAL_MS = 3_000;

/** How this tab is connected to the server for chat and call signaling. */
export function ChatConnectionStats() {
    const { hub, state } = useChat();
    const [measured, setMeasured] = useState<{ transport: string; rttMs: number } | null>(null);
    const connected = state.connection === "connected";

    useEffect(() => {
        if (!connected) return;
        let stopped = false;

        const measure = async () => {
            const start = performance.now();
            try {
                const transport = await hub.invoke<string>("GetTransport");
                if (!stopped) setMeasured({ transport, rttMs: performance.now() - start });
            } catch {
                if (!stopped) setMeasured(null);
            }
        };
        void measure();
        const timer = setInterval(() => void measure(), INTERVAL_MS);

        return () => {
            stopped = true;
            clearInterval(timer);
        };
    }, [hub, connected]);

    const current = connected ? measured : null;
    return (
        <div className="bg-black/80 text-white p-3 text-base leading-tight">
            <StatRow
                label="Chat connection"
                value={state.connection}
                explanation="Messages, online status and call setup all go through our server over this one connection. Only a call's audio and video can go directly between browsers."
            />
            <StatRow
                label="Transport"
                value={current?.transport ?? "-"}
                explanation="WebSockets keeps one connection open in both directions, so the server can push a message straight away. If it is blocked, SignalR falls back to Server-Sent Events or long polling."
            />
            <StatRow
                label="Round trip to server"
                value={current ? `${Math.round(current.rttMs)} ms` : "-"}
                explanation="Measured by calling a small method on the server and timing the reply, every 3 seconds."
            />
        </div>
    );
}
