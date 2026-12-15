import type { Contact } from "../types/chat";

const timeFormat = new Intl.DateTimeFormat(undefined, { hour: "2-digit", minute: "2-digit" });
const dayFormat = new Intl.DateTimeFormat(undefined, { day: "numeric", month: "short", year: "numeric" });

export function formatTime(iso: string): string {
    return timeFormat.format(new Date(iso));
}

export function isSameDay(a: string, b: string): boolean {
    return new Date(a).toDateString() === new Date(b).toDateString();
}

/** "Today", "Yesterday" or a date, in the user's local time zone. */
export function formatDay(iso: string, now = new Date()): string {
    const date = new Date(iso);
    if (date.toDateString() === now.toDateString()) return "Today";

    const yesterday = new Date(now);
    yesterday.setDate(now.getDate() - 1);
    if (date.toDateString() === yesterday.toDateString()) return "Yesterday";

    return dayFormat.format(date);
}

export function describeStatus(contact: Contact): string {
    if (contact.isBlocked) return "Blocked";
    if (contact.isOnline === null) return "Status not shown";
    return contact.isOnline ? "Online" : "Offline";
}
