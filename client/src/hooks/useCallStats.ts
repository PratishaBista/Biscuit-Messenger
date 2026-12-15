import { useEffect, useState } from "react";
import { useCall } from "../context/call";
import { readCallStats, type CallStats, type TimelineEntry } from "../lib/callStats";

const INTERVAL_MS = 1_000;

export interface CallDiagnostics {
    stats: CallStats;
    connectionState: RTCPeerConnectionState;
    iceState: RTCIceConnectionState;
    timeline: TimelineEntry[];
}

/** Samples the current call once a second while the calling component is mounted. Null before there is a connection. */
export function useCallStats(): CallDiagnostics | null {
    const { inspectCall } = useCall();
    const [diagnostics, setDiagnostics] = useState<CallDiagnostics | null>(null);

    useEffect(() => {
        let stopped = false;
        let timer: ReturnType<typeof setTimeout> | undefined;
        let previous: CallStats | null = null;

        const sample = async () => {
            const call = inspectCall();
            if (call) {
                try {
                    const stats = readCallStats(await call.pc.getStats(), previous);
                    if (stopped) return;
                    previous = stats;
                    setDiagnostics({
                        stats,
                        connectionState: call.pc.connectionState,
                        iceState: call.pc.iceConnectionState,
                        timeline: [...call.timeline],
                    });
                } catch {
                    // The connection closed while being read. The next sample finds out.
                }
            }
            if (!stopped) timer = setTimeout(() => void sample(), INTERVAL_MS);
        };
        void sample();

        return () => {
            stopped = true;
            clearTimeout(timer);
        };
    }, [inspectCall]);

    return diagnostics;
}
