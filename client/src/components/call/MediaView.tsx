import { useEffect, useRef } from "react";
import { cn } from "../../lib/utils";

interface VideoViewProps {
    stream: MediaStream | null;
    /** Always mute your own preview, or you hear yourself. */
    muted?: boolean;
    /** Mirror your own camera, like a mirror. */
    mirrored?: boolean;
    className?: string;
}

export function VideoView({ stream, muted, mirrored, className }: VideoViewProps) {
    const ref = useRef<HTMLVideoElement>(null);
    useEffect(() => {
        if (ref.current) ref.current.srcObject = stream;
    }, [stream]);

    return (
        <video
            ref={ref}
            autoPlay
            playsInline
            muted={muted}
            className={cn("bg-black object-cover", mirrored && "-scale-x-100", className)}
        />
    );
}

/** Plays the other side of an audio-only call. */
export function AudioSink({ stream }: { stream: MediaStream | null }) {
    const ref = useRef<HTMLAudioElement>(null);
    useEffect(() => {
        if (ref.current) ref.current.srcObject = stream;
    }, [stream]);

    return <audio ref={ref} autoPlay />;
}
