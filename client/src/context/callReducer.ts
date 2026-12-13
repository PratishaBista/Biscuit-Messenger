import type { CallKind, CallPeer } from "../types/call";

/**
 * idle → outgoing (ringing them) ─┐
 * idle → incoming (ringing me)  ──┴→ connecting (WebRTC negotiating) → active → ended → idle
 * Any phase can go to ended (reject, cancel, hang-up, timeout, failure).
 */
export type CallPhase = "idle" | "outgoing" | "incoming" | "connecting" | "active" | "ended";

export interface CallState {
    phase: CallPhase;
    /** Null only while an outgoing call is being placed. */
    callId: string | null;
    kind: CallKind;
    peer: CallPeer | null;
    direction: "outgoing" | "incoming" | null;
    localStream: MediaStream | null;
    remoteStream: MediaStream | null;
    micMuted: boolean;
    cameraOff: boolean;
    /** This side joined a video call without a camera (missing or in use); it can still see the peer. */
    cameraUnavailable: boolean;
    /** Epoch ms when media first connected; drives the call timer. */
    connectedAt: number | null;
    /** Media path dropped and the browser is trying to recover it. */
    mediaInterrupted: boolean;
    /** Shown on the "ended" screen. */
    endMessage: string | null;
}

export type CallAction =
    | { type: "dial"; peer: CallPeer; kind: CallKind }
    | { type: "dialed"; callId: string }
    | { type: "incoming"; callId: string; peer: CallPeer; kind: CallKind }
    | { type: "connecting" }
    | { type: "localStream"; stream: MediaStream; cameraUnavailable: boolean }
    | { type: "remoteStream"; stream: MediaStream }
    | { type: "mediaConnected"; at: number }
    | { type: "mediaInterrupted"; interrupted: boolean }
    | { type: "micMuted"; muted: boolean }
    | { type: "cameraOff"; off: boolean }
    | { type: "ended"; message: string }
    | { type: "reset" };

export const idleCall: CallState = {
    phase: "idle",
    callId: null,
    kind: "audio",
    peer: null,
    direction: null,
    localStream: null,
    remoteStream: null,
    micMuted: false,
    cameraOff: false,
    cameraUnavailable: false,
    connectedAt: null,
    mediaInterrupted: false,
    endMessage: null,
};

/** True while a call occupies this tab (the "ended" screen doesn't count: a new call may start). */
export function isBusy(phase: CallPhase): boolean {
    return phase !== "idle" && phase !== "ended";
}

export function callReducer(state: CallState, action: CallAction): CallState {
    switch (action.type) {
        case "dial":
            return isBusy(state.phase) ? state : { ...idleCall, phase: "outgoing", direction: "outgoing", peer: action.peer, kind: action.kind };

        case "dialed":
            return state.phase === "outgoing" ? { ...state, callId: action.callId } : state;

        case "incoming":
            return isBusy(state.phase)
                ? state
                : { ...idleCall, phase: "incoming", direction: "incoming", callId: action.callId, peer: action.peer, kind: action.kind };

        case "connecting":
            return state.phase === "outgoing" || state.phase === "incoming" ? { ...state, phase: "connecting" } : state;

        case "localStream":
            return isBusy(state.phase)
                ? { ...state, localStream: action.stream, cameraUnavailable: action.cameraUnavailable, cameraOff: state.cameraOff || action.cameraUnavailable }
                : state;

        case "remoteStream":
            return isBusy(state.phase) ? { ...state, remoteStream: action.stream } : state;

        case "mediaConnected":
            if (state.phase === "connecting") return { ...state, phase: "active", connectedAt: action.at, mediaInterrupted: false };
            return state.phase === "active" ? { ...state, mediaInterrupted: false } : state;

        case "mediaInterrupted":
            return state.phase === "active" ? { ...state, mediaInterrupted: action.interrupted } : state;

        case "micMuted":
            return { ...state, micMuted: action.muted };

        case "cameraOff":
            return state.cameraUnavailable ? state : { ...state, cameraOff: action.off };

        case "ended":
            return state.phase === "idle"
                ? state
                : { ...state, phase: "ended", localStream: null, remoteStream: null, mediaInterrupted: false, endMessage: action.message };

        case "reset":
            return idleCall;
    }
}
