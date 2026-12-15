import { useCallback, useEffect, useLayoutEffect, useMemo, useReducer, useRef, type ReactNode } from "react";
import { getHubErrorMessage } from "../services/chatHub";
import type { CallInspection, TimelineEntry } from "../lib/callStats";
import { getCallMedia, getMediaErrorMessage, stopStream, type CallMedia } from "../lib/media";
import type { CallEndReason, CallKind, CallPeer, IncomingCall } from "../types/call";
import { CallContext, type CallContextType } from "./call";
import { callReducer, idleCall, isBusy } from "./callReducer";
import { useChat } from "./chat";

const RING_TIMEOUT_MS = 30_000;
const ENDED_SCREEN_MS = 3_000;

/**
 * Everything one call owns outside React state. A new object per call: async steps compare
 * `session.current === s` after every await, so a call that was cancelled meanwhile stops quietly.
 */
interface Session {
    callId: string | null;
    pc: RTCPeerConnection | null;
    local: MediaStream | null;
    /** ICE candidates that arrived before the remote description was set. */
    pendingCandidates: RTCIceCandidateInit[];
    ringTimer?: ReturnType<typeof setTimeout>;
    /** Setup steps and when each first happened, for "Stats for nerds". */
    timeline: TimelineEntry[];
}

function newSession(callId: string | null, firstStep: string): Session {
    return { callId, pc: null, local: null, pendingCandidates: [], timeline: [{ label: firstStep, at: performance.now() }] };
}

function mark(s: Session, label: string) {
    if (!s.timeline.some((entry) => entry.label === label)) s.timeline.push({ label, at: performance.now() });
}

const ignore = () => {};

/**
 * 1-to-1 WebRTC calls over the chat hub connection.
 *
 * Roles are fixed: the caller creates the offer once the callee accepts, the callee answers. ICE candidates
 * trickle both ways through the hub. There is no renegotiation: mute and camera-off just disable tracks.
 */
export function CallProvider({ children }: { children: ReactNode }) {
    const { hub, state: chat } = useChat();
    const [call, dispatch] = useReducer(callReducer, idleCall);

    const callRef = useRef(call);
    useLayoutEffect(() => {
        callRef.current = call;
    });

    const session = useRef<Session | null>(null);
    const endedTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

    const teardown = useCallback(() => {
        const s = session.current;
        session.current = null;
        if (!s) return;

        clearTimeout(s.ringTimer);
        if (s.pc) {
            s.pc.onicecandidate = null;
            s.pc.ontrack = null;
            s.pc.oniceconnectionstatechange = null;
            s.pc.onconnectionstatechange = null;
            s.pc.close();
        }
        stopStream(s.local);
    }, []);

    /** Releases the call. With a message, shows the "ended" screen briefly; with null, closes straight away. */
    const finish = useCallback((message: string | null) => {
        teardown();
        clearTimeout(endedTimer.current);
        if (message === null) {
            dispatch({ type: "reset" });
            return;
        }
        dispatch({ type: "ended", message });
        endedTimer.current = setTimeout(() => dispatch({ type: "reset" }), ENDED_SCREEN_MS);
    }, [teardown]);

    /** Ends the call here and tells the server (which tells the peer). */
    const endCall = useCallback((message: string | null) => {
        const callId = session.current?.callId ?? callRef.current.callId;
        if (callId) hub.invoke("EndCall", callId).catch(ignore);
        finish(message);
    }, [hub, finish]);

    const createPeer = useCallback(async (s: Session): Promise<RTCPeerConnection | null> => {
        // Fetched for every call: short-lived TURN credentials, and "relay" only if the user hides their IP.
        const config = await hub.invoke<RTCConfiguration>("GetRtcConfig");
        if (session.current !== s || !s.local) return null;

        const pc = new RTCPeerConnection(config);
        s.pc = pc;
        s.local.getTracks().forEach((track) => pc.addTrack(track, s.local!));
        // A caller without a camera still wants the callee's video: without this the offer has no video
        // section at all. (The callee needs nothing extra: the caller's offer already carries one.)
        const { kind, direction } = callRef.current;
        if (kind === "video" && direction === "outgoing" && s.local.getVideoTracks().length === 0) {
            pc.addTransceiver("video", { direction: "recvonly" });
        }

        pc.onicecandidate = (e) => {
            if (e.candidate?.type) mark(s, `First ${e.candidate.type} address found`);
            if (e.candidate && s.callId) {
                hub.invoke("SendIceCandidate", s.callId, JSON.stringify(e.candidate.toJSON())).catch(ignore);
            }
        };
        pc.ontrack = (e) => dispatch({ type: "remoteStream", stream: e.streams[0] ?? new MediaStream([e.track]) });
        pc.oniceconnectionstatechange = () => {
            if (pc.iceConnectionState === "checking") mark(s, "Testing paths (ICE)");
            if (pc.iceConnectionState === "connected") mark(s, "Path found (ICE)");
        };
        pc.onconnectionstatechange = () => {
            if (session.current !== s) return;
            switch (pc.connectionState) {
                case "connected":
                    mark(s, "Encrypted and connected (DTLS)");
                    dispatch({ type: "mediaConnected", at: Date.now() });
                    break;
                case "disconnected": // often recovers on its own (e.g. switching networks)
                    dispatch({ type: "mediaInterrupted", interrupted: true });
                    break;
                case "failed":
                    endCall("Couldn't connect the call. A firewall or network may be blocking it.");
                    break;
            }
        };
        return pc;
    }, [hub, endCall]);

    const flushCandidates = async (s: Session) => {
        const pending = s.pendingCandidates.splice(0);
        for (const candidate of pending) {
            await s.pc?.addIceCandidate(candidate).catch(ignore);
        }
    };

    // ---------- Actions ----------

    const startCall = useCallback(async (peer: CallPeer, kind: CallKind) => {
        if (isBusy(callRef.current.phase) || session.current) return;
        clearTimeout(endedTimer.current);

        const s = newSession(null, "Call started");
        session.current = s;
        dispatch({ type: "dial", peer, kind });

        // Ask for the camera/microphone first, so a denied permission never rings the other side.
        let media: CallMedia;
        try {
            media = await getCallMedia(kind);
        } catch (err) {
            if (session.current === s) finish(getMediaErrorMessage(err, kind));
            return;
        }
        if (session.current !== s) {
            stopStream(media.stream); // cancelled while the permission prompt was open
            return;
        }
        mark(s, "Microphone ready");
        s.local = media.stream;
        dispatch({ type: "localStream", stream: media.stream, cameraUnavailable: media.cameraUnavailable });

        let callId: string;
        try {
            callId = await hub.invoke<string>("CallUser", peer.id, kind);
        } catch (err) {
            if (session.current === s) finish(getHubErrorMessage(err, "Couldn't place the call."));
            return;
        }
        if (session.current !== s) {
            hub.invoke("EndCall", callId).catch(ignore); // cancelled while the call was being placed
            return;
        }

        s.callId = callId;
        mark(s, "Ringing");
        dispatch({ type: "dialed", callId });
        s.ringTimer = setTimeout(() => {
            if (session.current === s) endCall("No answer.");
        }, RING_TIMEOUT_MS);
    }, [hub, finish, endCall]);

    const acceptCall = useCallback(async () => {
        const incoming = callRef.current;
        if (incoming.phase !== "incoming" || !incoming.callId || session.current) return;

        const s = newSession(incoming.callId, "Call accepted");
        session.current = s;
        dispatch({ type: "connecting" });

        let media: CallMedia;
        try {
            media = await getCallMedia(incoming.kind);
        } catch (err) {
            if (session.current === s) {
                hub.invoke("RejectCall", s.callId).catch(ignore);
                finish(getMediaErrorMessage(err, incoming.kind));
            }
            return;
        }
        if (session.current !== s) {
            stopStream(media.stream);
            return;
        }
        mark(s, "Microphone ready");
        s.local = media.stream;
        dispatch({ type: "localStream", stream: media.stream, cameraUnavailable: media.cameraUnavailable });

        try {
            // The peer connection must exist before accepting: the offer can arrive right after.
            if (!(await createPeer(s))) return;
            await hub.invoke("AcceptCall", s.callId);
        } catch (err) {
            if (session.current !== s) return;
            hub.invoke("RejectCall", s.callId).catch(ignore); // don't leave the caller ringing
            finish(getHubErrorMessage(err, "Couldn't answer the call."));
        }
    }, [hub, finish, createPeer]);

    const rejectCall = useCallback(() => {
        const incoming = callRef.current;
        if (incoming.phase !== "incoming" || !incoming.callId) return;
        hub.invoke("RejectCall", incoming.callId).catch(ignore);
        finish(null);
    }, [hub, finish]);

    const hangUp = useCallback(() => {
        const phase = callRef.current.phase;
        if (phase === "outgoing") endCall(null);
        else if (phase === "connecting" || phase === "active") endCall("Call ended.");
    }, [endCall]);

    const toggleMic = useCallback(() => {
        const muted = !callRef.current.micMuted;
        session.current?.local?.getAudioTracks().forEach((track) => { track.enabled = !muted; });
        dispatch({ type: "micMuted", muted });
    }, []);

    const toggleCamera = useCallback(() => {
        const off = !callRef.current.cameraOff;
        session.current?.local?.getVideoTracks().forEach((track) => { track.enabled = !off; });
        dispatch({ type: "cameraOff", off });
    }, []);

    const dismiss = useCallback(() => {
        if (callRef.current.phase !== "ended") return;
        clearTimeout(endedTimer.current);
        dispatch({ type: "reset" });
    }, []);

    const inspectCall = useCallback((): CallInspection | null => {
        const s = session.current;
        return s?.pc ? { pc: s.pc, timeline: s.timeline } : null;
    }, []);

    // ---------- Hub events ----------

    useEffect(() => {
        const peerName = () => {
            const peer = callRef.current.peer;
            return peer ? peer.userName : "They";
        };

        const onAccepted = async (callId: string) => {
            const s = session.current;
            if (!s || s.callId !== callId || s.pc) return;
            clearTimeout(s.ringTimer);
            mark(s, "Answered");
            dispatch({ type: "connecting" });
            try {
                const pc = await createPeer(s);
                if (!pc) return;
                const offer = await pc.createOffer();
                await pc.setLocalDescription(offer);
                if (session.current !== s) return;
                mark(s, "Offer sent (SDP)");
                await hub.invoke("SendOffer", callId, offer.sdp);
            } catch {
                if (session.current === s) endCall("Couldn't start the call.");
            }
        };

        const onOffer = async (callId: string, sdp: string) => {
            const s = session.current;
            if (!s?.pc || s.callId !== callId) return;
            try {
                mark(s, "Offer received (SDP)");
                await s.pc.setRemoteDescription({ type: "offer", sdp });
                await flushCandidates(s);
                const answer = await s.pc.createAnswer();
                await s.pc.setLocalDescription(answer);
                if (session.current !== s) return;
                mark(s, "Answer sent (SDP)");
                await hub.invoke("SendAnswer", callId, answer.sdp);
            } catch {
                if (session.current === s) endCall("Couldn't connect the call.");
            }
        };

        const onAnswer = async (callId: string, sdp: string) => {
            const s = session.current;
            if (!s?.pc || s.callId !== callId) return;
            try {
                mark(s, "Answer received (SDP)");
                await s.pc.setRemoteDescription({ type: "answer", sdp });
                await flushCandidates(s);
            } catch {
                if (session.current === s) endCall("Couldn't connect the call.");
            }
        };

        const onCandidate = (callId: string, json: string) => {
            const s = session.current;
            if (!s || s.callId !== callId) return;
            let candidate: RTCIceCandidateInit;
            try {
                candidate = JSON.parse(json);
            } catch {
                return;
            }
            if (s.pc?.remoteDescription) s.pc.addIceCandidate(candidate).catch(ignore);
            else s.pendingCandidates.push(candidate);
        };

        const onEnded = (callId: string, reason: CallEndReason) => {
            const current = callRef.current;
            if (current.callId !== callId || !isBusy(current.phase)) return;

            if (reason === "answered-elsewhere") return finish(null); // another of my tabs took it
            if (current.phase === "incoming") {
                return finish(reason === "cancelled" ? `Missed call from ${peerName()}.` : null);
            }
            const messages: Record<CallEndReason, string> = {
                rejected: `${peerName()} declined the call.`,
                cancelled: "Call cancelled.",
                ended: "Call ended.",
                disconnected: `${peerName()} lost connection.`,
                "answered-elsewhere": "Call ended.",
            };
            finish(messages[reason]);
        };

        return hub.subscribe((event, args) => {
            switch (event) {
                case "IncomingCall": {
                    if (isBusy(callRef.current.phase)) return; // the server treats us as busy; just in case
                    const { callId, caller, kind } = args[0] as IncomingCall;
                    clearTimeout(endedTimer.current);
                    dispatch({ type: "incoming", callId, peer: caller, kind });
                    return;
                }
                case "CallAccepted":
                    return void onAccepted(args[0] as string);
                case "CallEnded":
                    return onEnded(args[0] as string, args[1] as CallEndReason);
                case "ReceiveOffer":
                    return void onOffer(args[0] as string, args[1] as string);
                case "ReceiveAnswer":
                    return void onAnswer(args[0] as string, args[1] as string);
                case "ReceiveIceCandidate":
                    return onCandidate(args[0] as string, args[1] as string);
            }
        });
    }, [hub, createPeer, endCall, finish]);

    // The server ends calls whose signaling connection closed, so a lost hub connection ends the call here too.
    const connected = chat.connection === "connected";
    useEffect(() => {
        if (!connected && isBusy(callRef.current.phase)) finish("Connection lost. The call ended.");
    }, [connected, finish]);

    // Leaving the chat screen (e.g. logout) releases the camera and microphone.
    useEffect(() => () => {
        teardown();
        clearTimeout(endedTimer.current);
    }, [teardown]);

    const value = useMemo<CallContextType>(() => ({
        call,
        startCall: (peer, kind) => void startCall(peer, kind),
        acceptCall: () => void acceptCall(),
        rejectCall,
        hangUp,
        toggleMic,
        toggleCamera,
        dismiss,
        inspectCall,
    }), [call, startCall, acceptCall, rejectCall, hangUp, toggleMic, toggleCamera, dismiss, inspectCall]);

    return <CallContext.Provider value={value}>{children}</CallContext.Provider>;
}
