import { createContext, useContext } from "react";
import type { CallKind, CallPeer } from "../types/call";
import type { CallState } from "./callReducer";

export interface CallContextType {
    call: CallState;
    startCall: (peer: CallPeer, kind: CallKind) => void;
    acceptCall: () => void;
    rejectCall: () => void;
    /** Hang up, or cancel an outgoing call that hasn't been answered. */
    hangUp: () => void;
    toggleMic: () => void;
    toggleCamera: () => void;
    /** Close the "call ended" screen early. */
    dismiss: () => void;
}

export const CallContext = createContext<CallContextType | undefined>(undefined);

export function useCall() {
    const context = useContext(CallContext);
    if (!context) {
        throw new Error("useCall must be used within a CallProvider");
    }
    return context;
}
