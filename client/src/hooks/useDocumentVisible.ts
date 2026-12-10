import { useSyncExternalStore } from "react";

function subscribe(onChange: () => void) {
    document.addEventListener("visibilitychange", onChange);
    return () => document.removeEventListener("visibilitychange", onChange);
}

/** True while this tab is visible. A message only counts as read once its conversation is actually on screen. */
export function useDocumentVisible(): boolean {
    return useSyncExternalStore(subscribe, () => document.visibilityState === "visible");
}
