import { useEffect, useState } from "react";

/** "m:ss" (or "h:mm:ss") since `since`, updated every second. Empty while `since` is null. */
export function useCallDuration(since: number | null): string {
    const [now, setNow] = useState(() => Date.now());

    useEffect(() => {
        if (since === null) return;
        const timer = setInterval(() => setNow(Date.now()), 1_000);
        return () => clearInterval(timer);
    }, [since]);

    if (since === null) return "";
    const total = Math.max(0, Math.floor((now - since) / 1_000));
    const h = Math.floor(total / 3600);
    const m = Math.floor((total % 3600) / 60);
    const s = String(total % 60).padStart(2, "0");
    return h > 0 ? `${h}:${String(m).padStart(2, "0")}:${s}` : `${m}:${s}`;
}
