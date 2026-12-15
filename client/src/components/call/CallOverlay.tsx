import type { ReactNode } from "react";
import { Mic, MicOff, Phone, PhoneOff, Video, VideoOff } from "lucide-react";
import { useCall } from "../../context/call";
import { useCallDuration } from "../../hooks/useCallDuration";
import { useNerdStats } from "../../hooks/useNerdStats";
import { useRingtone } from "../../hooks/useRingtone";
import { cn } from "../../lib/utils";
import { UserAvatar } from "../ui/UserAvatar";
import { NerdStats } from "./NerdStats";
import { AudioSink, VideoView } from "./MediaView";

interface RoundButtonProps {
    onClick: () => void;
    label: string;
    className?: string;
    disabled?: boolean;
    children: ReactNode;
}

function RoundButton({ onClick, label, className, disabled, children }: RoundButtonProps) {
    return (
        <button
            type="button"
            onClick={onClick}
            disabled={disabled}
            aria-label={label}
            title={label}
            className={cn("btn flex items-center gap-2 h-11 px-4 disabled:opacity-50 disabled:cursor-not-allowed", className)}
        >
            {children}
            <span className="hidden sm:inline">{label}</span>
        </button>
    );
}

/** The call window: incoming prompt, ringing, the call itself, and a short "ended" notice. */
export function CallOverlay() {
    const { call, acceptCall, rejectCall, hangUp, toggleMic, toggleCamera, dismiss } = useCall();
    const [nerdStats] = useNerdStats();
    const duration = useCallDuration(call.phase === "active" ? call.connectedAt : null);

    useRingtone(call.phase === "incoming", "incoming");
    useRingtone(call.phase === "outgoing" && call.callId !== null, "outgoing");

    if (call.phase === "idle" || !call.peer) return null;

    const name = call.peer.userName;
    const isVideo = call.kind === "video";
    const inCall = call.phase === "connecting" || call.phase === "active";
    const kindLabel = isVideo ? "video call" : "voice call";
    // The peer may have joined without a camera: show their avatar rather than a black screen.
    const remoteHasVideo = (call.remoteStream?.getVideoTracks().length ?? 0) > 0;

    const title =
        call.phase === "incoming" ? "INCOMING_CALL"
        : call.phase === "outgoing" ? "CALLING"
        : call.phase === "ended" ? "CALL_ENDED"
        : "CALL";

    const status =
        call.phase === "incoming" ? `Incoming ${kindLabel}...`
        : call.phase === "outgoing" ? (call.callId ? "Ringing..." : "Starting...")
        : call.phase === "connecting" ? "Connecting..."
        : call.phase === "active" ? duration
        : call.endMessage;

    const avatar = (
        <div className="flex flex-col items-center gap-3 text-center">
            <UserAvatar name={call.peer.userName} src={call.peer.profilePicture} size={96} />
            <div className="leading-tight">
                <p className="text-2xl">{name}</p>
                <p className="text-text-muted" aria-live="polite">{status}</p>
            </div>
        </div>
    );

    return (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-2 md:p-6" role="dialog" aria-modal="true" aria-label={`${kindLabel} with ${name}`}>
            <div
                className={cn(
                    "app-window w-full flex flex-col shadow-[8px_8px_0px_0px_rgba(0,0,0,0.3)]",
                    inCall && isVideo ? "max-w-4xl h-full max-h-[90dvh]" : inCall && nerdStats ? "max-w-md max-h-full" : "max-w-sm",
                )}
            >
                <div className="title-bar shrink-0">
                    <span>{title}</span>
                    {call.phase === "active" && <span className="font-small-pixel text-[10px]">{duration}</span>}
                </div>

                <div className="flex-1 min-h-0 flex flex-col gap-4 p-4 font-pixel">
                    {/* Video stage */}
                    {inCall && isVideo ? (
                        <div className="relative flex-1 min-h-0 bevel-inset bg-black overflow-hidden">
                            <VideoView stream={call.remoteStream} className="w-full h-full object-contain" />
                            {call.phase === "active" && !remoteHasVideo && (
                                <div className="absolute inset-0 flex flex-col items-center justify-center gap-2 text-white">
                                    <UserAvatar name={call.peer.userName} src={call.peer.profilePicture} size={96} />
                                    <p>{name} has no camera on.</p>
                                </div>
                            )}
                            {call.phase === "connecting" && (
                                <div className="absolute inset-0 flex items-center justify-center text-white">Connecting to {name}...</div>
                            )}
                            {nerdStats && <NerdStats className="absolute top-2 left-2 z-10 w-80 max-w-[calc(100%-1rem)] max-h-[calc(100%-1rem)]" />}
                            <div className="absolute bottom-2 right-2 w-1/4 min-w-24 aspect-video border-2 border-white bg-black">
                                {call.cameraOff
                                    ? <div className="w-full h-full flex items-center justify-center text-white text-sm">{call.cameraUnavailable ? "No camera" : "Camera off"}</div>
                                    : <VideoView stream={call.localStream} muted mirrored className="w-full h-full" />}
                            </div>
                        </div>
                    ) : (
                        <>
                            {avatar}
                            {call.phase === "outgoing" && isVideo && call.localStream && (
                                <VideoView stream={call.localStream} muted mirrored className="w-full aspect-video bevel-inset" />
                            )}
                        </>
                    )}

                    {inCall && !isVideo && <AudioSink stream={call.remoteStream} />}
                    {inCall && !isVideo && nerdStats && <NerdStats className="min-h-0" />}

                    {inCall && isVideo && call.cameraUnavailable && (
                        <p className="text-center font-small-pixel text-[10px] uppercase bg-[#FFD700]/60 px-2 py-1" role="status">
                            Your camera is unavailable (in use or missing). {name} can still hear you.
                        </p>
                    )}

                    {call.mediaInterrupted && (
                        <p className="text-center font-small-pixel text-[10px] uppercase bg-[#FFD700]/60 px-2 py-1" role="status">
                            Connection unstable. Reconnecting...
                        </p>
                    )}

                    {/* Controls */}
                    <div className="flex items-center justify-center gap-3 flex-wrap shrink-0">
                        {call.phase === "incoming" && (
                            <>
                                <RoundButton onClick={rejectCall} label="Decline" className="bg-danger text-white">
                                    <PhoneOff size={16} aria-hidden />
                                </RoundButton>
                                <RoundButton onClick={acceptCall} label="Accept" className="bg-success">
                                    {isVideo ? <Video size={16} aria-hidden /> : <Phone size={16} aria-hidden />}
                                </RoundButton>
                            </>
                        )}

                        {call.phase === "outgoing" && (
                            <RoundButton onClick={hangUp} label="Cancel" className="bg-danger text-white">
                                <PhoneOff size={16} aria-hidden />
                            </RoundButton>
                        )}

                        {inCall && (
                            <>
                                <RoundButton onClick={toggleMic} label={call.micMuted ? "Unmute" : "Mute"} className={cn(call.micMuted && "bg-[#FFD700]")}>
                                    {call.micMuted ? <MicOff size={16} aria-hidden /> : <Mic size={16} aria-hidden />}
                                </RoundButton>
                                {isVideo && (
                                    <RoundButton
                                        onClick={toggleCamera}
                                        disabled={call.cameraUnavailable}
                                        label={call.cameraUnavailable ? "No camera" : call.cameraOff ? "Camera on" : "Camera off"}
                                        className={cn(call.cameraOff && "bg-[#FFD700]")}
                                    >
                                        {call.cameraOff ? <VideoOff size={16} aria-hidden /> : <Video size={16} aria-hidden />}
                                    </RoundButton>
                                )}
                                <RoundButton onClick={hangUp} label="Hang up" className="bg-danger text-white">
                                    <PhoneOff size={16} aria-hidden />
                                </RoundButton>
                            </>
                        )}

                        {call.phase === "ended" && (
                            <RoundButton onClick={dismiss} label="Close">
                                <span aria-hidden>X</span>
                            </RoundButton>
                        )}
                    </div>
                </div>
            </div>
        </div>
    );
}
