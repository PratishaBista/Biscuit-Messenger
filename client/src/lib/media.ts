import type { CallKind } from "../types/call";

const AUDIO: MediaTrackConstraints = { echoCancellation: true, noiseSuppression: true, autoGainControl: true };
const VIDEO: MediaTrackConstraints = { width: { ideal: 1280 }, height: { ideal: 720 }, facingMode: "user" };

/** Camera problems a video call can survive by carrying on with audio only. */
const CAMERA_DEVICE_ERRORS = new Set(["NotReadableError", "NotFoundError", "OverconstrainedError", "AbortError"]);

export interface CallMedia {
    stream: MediaStream;
    /** A video call whose camera is missing or busy: it goes ahead with audio only. */
    cameraUnavailable: boolean;
}

export async function getCallMedia(kind: CallKind): Promise<CallMedia> {
    if (!navigator.mediaDevices?.getUserMedia) {
        // Only available in secure contexts: https, or http://localhost.
        throw new DOMException("Calls need a secure (https) connection.", "SecurityError");
    }
    if (kind === "audio") {
        return { stream: await navigator.mediaDevices.getUserMedia({ audio: AUDIO }), cameraUnavailable: false };
    }
    try {
        return { stream: await navigator.mediaDevices.getUserMedia({ audio: AUDIO, video: VIDEO }), cameraUnavailable: false };
    } catch (err) {
        if (!(err instanceof DOMException) || !CAMERA_DEVICE_ERRORS.has(err.name)) throw err;
        // The camera is in use (e.g. by another browser) or missing: still try the microphone on its own.
        // If that fails too, the error is about the microphone and is reported as such.
        return { stream: await navigator.mediaDevices.getUserMedia({ audio: AUDIO }), cameraUnavailable: true };
    }
}

/** A user-facing reason for a getUserMedia failure. */
export function getMediaErrorMessage(err: unknown, kind: CallKind): string {
    const devices = kind === "video" ? "camera and microphone" : "microphone";
    if (err instanceof DOMException) {
        switch (err.name) {
            case "NotAllowedError":
                return `Permission to use your ${devices} was denied. Allow it in the browser's site settings.`;
            case "NotFoundError":
            case "OverconstrainedError":
                return `No ${devices} found.`;
            case "NotReadableError":
                return `Your ${devices} is in use by another app or tab.`;
            case "SecurityError":
                return "Calls need a secure (https) connection.";
        }
    }
    return `Couldn't start your ${devices}.`;
}

export function stopStream(stream: MediaStream | null) {
    stream?.getTracks().forEach((track) => track.stop());
}
