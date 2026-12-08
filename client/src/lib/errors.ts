import { isAxiosError } from "axios";

/** Extracts a user-facing message from an API error ({ error, message } envelope) or a network failure. */
export function getErrorMessage(err: unknown, fallback = "Connection failed."): string {
    if (isAxiosError(err)) {
        const data = err.response?.data as { message?: string; error?: string } | undefined;
        return data?.message || data?.error || fallback;
    }
    return fallback;
}
