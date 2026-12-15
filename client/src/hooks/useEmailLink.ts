import { useLocation } from "react-router-dom";

/** What a link in an email carries: whose account, and proof that they received it. Null if it's incomplete. */
export function useEmailLink(): { id: string; token: string } | null {
    // After the #, which browsers never send to a server, so it can't end up in logs.
    const params = new URLSearchParams(useLocation().hash.slice(1));
    const id = params.get("id");
    const token = params.get("token");
    return id && token ? { id, token } : null;
}
