import { useSyncExternalStore } from "react";

const KEY = "nerdStats";
const listeners = new Set<() => void>();

function subscribe(onChange: () => void) {
    listeners.add(onChange);
    window.addEventListener("storage", onChange); // changes made in other tabs
    return () => {
        listeners.delete(onChange);
        window.removeEventListener("storage", onChange);
    };
}

function setEnabled(enabled: boolean) {
    if (enabled) localStorage.setItem(KEY, "on");
    else localStorage.removeItem(KEY);
    listeners.forEach((listener) => listener());
}

/** Whether "Stats for nerds" is on. A display preference, so it is kept in this browser and not on the account. */
export function useNerdStats(): [boolean, (enabled: boolean) => void] {
    return [useSyncExternalStore(subscribe, () => localStorage.getItem(KEY) === "on"), setEnabled];
}
