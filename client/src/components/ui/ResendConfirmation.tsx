import { useState } from "react";
import { getErrorMessage } from "../../lib/errors";
import { api } from "../../services/api";
import { ErrorMessage } from "./ErrorMessage";

/** Sends the confirmation email again. `identifier` is an email address or a username. */
export function ResendConfirmation({ identifier }: { identifier: string }) {
    const [state, setState] = useState<"idle" | "sending" | "sent">("idle");
    const [error, setError] = useState("");

    const resend = async () => {
        setError("");
        setState("sending");
        try {
            await api.post("/account/resend-confirmation", { identifier });
            setState("sent");
        } catch (err) {
            setError(getErrorMessage(err));
            setState("idle");
        }
    };

    return (
        <div className="space-y-3 text-center">
            <ErrorMessage message={error} />
            {state === "sent"
                ? <p role="status" className="text-sm font-small-pixel">Sent again. It can take a minute to arrive.</p>
                : (
                    <button type="button" className="btn px-4 py-2 disabled:opacity-50" disabled={state === "sending"} onClick={resend}>
                        Send the email again
                    </button>
                )}
        </div>
    );
}
