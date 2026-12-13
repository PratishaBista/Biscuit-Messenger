import { useEffect } from "react";

/**
 * A synthesised two-tone ring while `active` (no audio file to ship). Browsers may block audio until the user
 * has interacted with the page; then it stays silent and the on-screen prompt still shows.
 */
export function useRingtone(active: boolean, pattern: "incoming" | "outgoing") {
    useEffect(() => {
        if (!active) return;

        let context: AudioContext;
        try {
            context = new AudioContext();
        } catch {
            return;
        }

        const beep = (frequency: number, start: number, duration: number) => {
            const osc = context.createOscillator();
            const gain = context.createGain();
            osc.type = "square";
            osc.frequency.value = frequency;
            gain.gain.value = pattern === "incoming" ? 0.04 : 0.02;
            osc.connect(gain).connect(context.destination);
            osc.start(context.currentTime + start);
            osc.stop(context.currentTime + start + duration);
        };

        const ring = () => {
            if (pattern === "incoming") {
                beep(880, 0, 0.15);
                beep(660, 0.2, 0.15);
                beep(880, 0.4, 0.15);
            } else {
                beep(440, 0, 0.6);
            }
        };

        ring();
        const timer = setInterval(ring, pattern === "incoming" ? 1_800 : 3_000);
        return () => {
            clearInterval(timer);
            void context.close();
        };
    }, [active, pattern]);
}
