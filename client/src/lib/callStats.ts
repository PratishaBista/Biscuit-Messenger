/** Turns the browser's raw WebRTC statistics (RTCPeerConnection.getStats) into what "Stats for nerds" shows. */

export interface TimelineEntry {
    label: string;
    /** performance.now() */
    at: number;
}

/** A live view into the current call, for diagnostics. */
export interface CallInspection {
    pc: RTCPeerConnection;
    timeline: readonly TimelineEntry[];
}

export interface MediaStats {
    kind: string;
    codec: string | null;
    jitterMs: number | null;
    packetsLost: number;
    packetsReceived: number;
    width: number | null;
    height: number | null;
    fps: number | null;
}

export interface CallStats {
    /** The candidate pair in use. Null until ICE has picked one. */
    path: {
        localType: string;
        remoteType: string;
        /** Whether each side sends through a TURN relay. The types alone don't always say: see readCallStats. */
        localRelayed: boolean;
        remoteRelayed: boolean;
        /** Between the two ends of the pair. */
        protocol: string;
        /** Between this browser and its own relay, when one is used. */
        relayProtocol: string | null;
        localAddress: string | null;
        rttMs: number | null;
    } | null;
    /** This browser's address as a STUN server saw it. */
    publicAddress: string | null;
    /** How many addresses of each type this browser found. */
    gathered: Record<string, number>;
    sendKbps: number | null;
    receiveKbps: number | null;
    dtlsState: string | null;
    tlsVersion: string | null;
    srtpCipher: string | null;
    received: MediaStats[];
    /** For working out rates from the next sample. */
    sample: { pairId: string; at: number; sent: number; received: number } | null;
}

// Browsers differ in which fields they report, so every field is optional here.
interface RawStat {
    id: string;
    type: string;
    timestamp: number;
    [key: string]: unknown;
}

const text = (value: unknown) => (typeof value === "string" && value ? value : null);
const num = (value: unknown) => (typeof value === "number" ? value : null);
const ms = (seconds: unknown) => (typeof seconds === "number" ? seconds * 1_000 : null);

/** Version numbers as they appear on the wire, in hex. */
const TLS_VERSIONS: Record<string, string> = { FEFF: "DTLS 1.0", FEFD: "DTLS 1.2", FEFC: "DTLS 1.3" };

/** A STUN server on the same network reports a private address, which isn't the public one. */
const PRIVATE_IPV4 = /^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)/;

function formatAddress(candidate: RawStat): string | null {
    const address = text(candidate.address);
    if (!address) return null;
    const port = num(candidate.port);
    const host = address.includes(":") ? `[${address}]` : address;
    return port === null ? host : `${host}:${port}`;
}

export function readCallStats(report: RTCStatsReport, previous: CallStats | null): CallStats {
    const all: RawStat[] = [];
    report.forEach((stat: RawStat) => all.push(stat));
    const byId = (id: unknown) => all.find((s) => s.id === id);

    const transport = all.find((s) => s.type === "transport");
    const pair = byId(transport?.selectedCandidatePairId)
        ?? all.find((s) => s.type === "candidate-pair" && (s.selected === true || (s.nominated === true && s.state === "succeeded")));
    const local = byId(pair?.localCandidateId);
    // Only the type is taken from the remote candidate, never its address: this panel mustn't become a way to
    // look up where someone is.
    const remote = byId(pair?.remoteCandidateId);

    // If there is another NAT between the relay and the peer, a relayed address shows up as prflx. On our side the
    // relay protocol still gives it away. On theirs, it must be a relay if relays are all they offered.
    const offered = all.filter((s) => s.type === "remote-candidate" && s.candidateType !== "prflx");
    const localRelayed = local?.candidateType === "relay" || text(local?.relayProtocol) !== null;
    const remoteRelayed = remote?.candidateType === "relay"
        || (remote?.candidateType === "prflx" && offered.length > 0 && offered.every((s) => s.candidateType === "relay"));

    const own = all.filter((s) => s.type === "local-candidate");
    const publicAddress = own
        .filter((s) => s.candidateType === "srflx")
        .map((s) => text(s.address))
        .find((address) => address !== null && !PRIVATE_IPV4.test(address)) ?? null;
    const gathered: Record<string, number> = {};
    for (const candidate of own) {
        const type = text(candidate.candidateType);
        if (type) gathered[type] = (gathered[type] ?? 0) + 1;
    }

    const sample = pair
        ? { pairId: pair.id, at: pair.timestamp, sent: num(pair.bytesSent) ?? 0, received: num(pair.bytesReceived) ?? 0 }
        : null;
    // Counters are per pair, so a rate only makes sense while ICE stays on the same one.
    const before = previous?.sample && previous.sample.pairId === sample?.pairId ? previous.sample : null;
    const kbps = (key: "sent" | "received") =>
        sample && before && sample.at > before.at ? ((sample[key] - before[key]) * 8) / (sample.at - before.at) : null;

    return {
        path: pair && local && remote ? {
            localType: text(local.candidateType) ?? "unknown",
            remoteType: text(remote.candidateType) ?? "unknown",
            localRelayed,
            remoteRelayed,
            protocol: (text(local.protocol) ?? "unknown").toUpperCase(),
            relayProtocol: text(local.relayProtocol)?.toUpperCase() ?? null,
            localAddress: formatAddress(local),
            rttMs: ms(pair.currentRoundTripTime),
        } : null,
        publicAddress,
        gathered,
        sendKbps: kbps("sent"),
        receiveKbps: kbps("received"),
        dtlsState: text(transport?.dtlsState),
        tlsVersion: TLS_VERSIONS[text(transport?.tlsVersion)?.toUpperCase() ?? ""] ?? text(transport?.tlsVersion),
        srtpCipher: text(transport?.srtpCipher),
        received: all.filter((s) => s.type === "inbound-rtp").map((s) => ({
            kind: text(s.kind) ?? "media",
            codec: text(byId(s.codecId)?.mimeType)?.split("/")[1] ?? null,
            jitterMs: ms(s.jitter),
            packetsLost: Math.max(0, num(s.packetsLost) ?? 0),
            packetsReceived: num(s.packetsReceived) ?? 0,
            width: num(s.frameWidth),
            height: num(s.frameHeight),
            fps: num(s.framesPerSecond),
        })),
        sample,
    };
}
