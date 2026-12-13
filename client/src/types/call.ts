/** Call shapes exchanged with ChatHub. Keep in sync with API/DTOs/CallDtos.cs. */

export type CallKind = "audio" | "video";

export interface CallPeer {
    id: string;
    userName: string;
    fullName: string | null;
    profilePicture: string | null;
}

export interface IncomingCall {
    callId: string;
    caller: CallPeer;
    kind: CallKind;
}

export type CallEndReason = "rejected" | "cancelled" | "ended" | "disconnected" | "answered-elsewhere";
