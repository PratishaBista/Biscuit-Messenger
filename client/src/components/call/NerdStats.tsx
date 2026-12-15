import type { ReactNode } from "react";
import { useCallStats, type CallDiagnostics } from "../../hooks/useCallStats";
import type { CallStats, MediaStats } from "../../lib/callStats";
import { cn } from "../../lib/utils";
import { StatRow } from "../ui/StatRow";

/** ICE candidate types, in plain words. */
const ADDRESS_TYPES: Record<string, string> = {
    host: "local (host)",
    srflx: "public (srflx)",
    prflx: "discovered (prflx)",
    relay: "relay",
};
const describeType = (type: string) => ADDRESS_TYPES[type] ?? type;

const withUnit = (value: number | null, unit: string) => (value === null ? null : `${Math.round(value)} ${unit}`);

function describeRoute(path: CallStats["path"]): string {
    if (!path) return "finding a path...";
    if (path.localRelayed && path.remoteRelayed) return "Relayed on both sides";
    if (path.localRelayed) return "Relayed on your side";
    if (path.remoteRelayed) return "Relayed on their side";
    return "Direct";
}

/** The "Stats for nerds" panel: how this call is really connected, sampled once a second. */
export function NerdStats({ className }: { className?: string }) {
    const diagnostics = useCallStats();

    return (
        <details open className={cn("bg-black/80 text-white p-3 text-base leading-tight overflow-y-auto text-left", className)}>
            <summary className="cursor-pointer font-small-pixel text-[10px] uppercase">Stats for nerds</summary>
            {diagnostics ? <Diagnostics {...diagnostics} /> : <p className="pt-2">Waiting for the connection...</p>}
        </details>
    );
}

function Group({ title, children }: { title: string; children: ReactNode }) {
    return (
        <section>
            <h3 className="font-small-pixel text-[10px] border-b border-white/40 mb-1">{title}</h3>
            {children}
        </section>
    );
}

function Diagnostics({ stats, connectionState, iceState, timeline }: CallDiagnostics) {
    const { path } = stats;
    const start = timeline[0]?.at ?? 0;

    return (
        <div className="space-y-3 pt-2">
            <Group title="Path">
                <StatRow
                    label="Route"
                    value={describeRoute(path)}
                    explanation="Direct: audio and video travel straight between the two browsers. Relayed: they pass through a TURN server, which adds delay but works behind strict networks and hides your IP."
                />
                <StatRow
                    label="Your address type"
                    value={path && describeType(path.localType)}
                    explanation="Host is an address on your own device. Srflx is your public address, learned from a STUN server. Prflx only turned up during the connection tests. Relay belongs to the TURN server."
                />
                <StatRow
                    label="Their address type"
                    value={path && describeType(path.remoteType)}
                    explanation="The same types, for the other person. Their actual address is deliberately not shown."
                />
                <StatRow
                    label="Address in use"
                    value={path && path.localAddress}
                    explanation="The address and port your side of the call uses. If the route is relayed on your side, this is the relay's address, not yours."
                />
                <StatRow
                    label="Your public address"
                    value={stats.publicAddress ?? "none found"}
                    explanation="What a STUN server saw. Your router swaps your device's private address for this one (NAT). With Always relay on, STUN isn't asked, so there is nothing here."
                />
                <StatRow
                    label="Transport"
                    value={path && (path.relayProtocol ? `${path.protocol}, ${path.relayProtocol} to the relay` : path.protocol)}
                    explanation="Calls prefer UDP: a lost packet is simply skipped. TCP would resend it and hold up everything behind it, which sounds worse than a tiny gap."
                />
                <StatRow
                    label="Addresses found"
                    value={Object.entries(stats.gathered).map(([type, count]) => `${count} ${type}`).join(", ") || "none yet"}
                    explanation="ICE collects every address you might be reachable at, tests pairs of yours and theirs, and keeps the best pair that works."
                />
            </Group>

            <Group title="Quality">
                <StatRow
                    label="Round trip"
                    value={path && withUnit(path.rttMs, "ms")}
                    explanation="Time for a packet to reach the other side and for the reply to come back. Above roughly 300 ms, people start talking over each other."
                />
                <StatRow
                    label="Sending"
                    value={withUnit(stats.sendKbps, "kbit/s")}
                    explanation="How much data you send. The browser lowers it when the network looks congested."
                />
                <StatRow
                    label="Receiving"
                    value={withUnit(stats.receiveKbps, "kbit/s")}
                    explanation="How much data arrives for this call."
                />
                {stats.received.map((media) => <IncomingMedia key={media.kind} media={media} />)}
            </Group>

            <Group title="Encryption">
                <StatRow
                    label="Handshake"
                    value={[stats.tlsVersion, stats.dtlsState].filter(Boolean).join(", ") || null}
                    explanation="DTLS is TLS for UDP. The two browsers use it to agree on keys with each other, so a relay only ever sees encrypted packets."
                />
                <StatRow
                    label="Media cipher"
                    value={stats.srtpCipher}
                    explanation="SRTP encrypts every audio and video packet, using keys from the handshake. WebRTC doesn't allow unencrypted calls."
                />
            </Group>

            <Group title="State">
                <StatRow
                    label="Connection"
                    value={connectionState}
                    explanation="The overall state. It is connected once both the network path (ICE) and the encryption (DTLS) are up."
                />
                <StatRow
                    label="ICE"
                    value={iceState}
                    explanation="State of the search for a path. Disconnected often recovers by itself, for example after a Wi-Fi hiccup."
                />
            </Group>

            <Group title="How this call connected">
                <ol>
                    {timeline.map((entry) => (
                        <li key={entry.label} className="flex justify-between gap-4">
                            <span>{entry.label}</span>
                            <span className="opacity-70 shrink-0">+{Math.round(entry.at - start)} ms</span>
                        </li>
                    ))}
                </ol>
            </Group>
        </div>
    );
}

function IncomingMedia({ media }: { media: MediaStats }) {
    const total = media.packetsLost + media.packetsReceived;
    const loss = total === 0 ? 0 : (media.packetsLost / total) * 100;
    const format = [
        media.codec,
        media.width && media.height ? `${media.width}x${media.height}` : null,
        withUnit(media.fps, "fps"),
    ].filter(Boolean).join(", ");

    return (
        <>
            <StatRow
                label={`Incoming ${media.kind}`}
                value={format || null}
                explanation="The codec compresses the media. The browsers agreed on it in the offer and answer (SDP)."
            />
            <StatRow
                label={`Jitter (${media.kind})`}
                value={media.jitterMs === null ? null : `${media.jitterMs.toFixed(1)} ms`}
                explanation="How unevenly packets arrive. The browser keeps a small buffer to smooth this out, which adds delay."
            />
            <StatRow
                label={`Packet loss (${media.kind})`}
                value={`${loss.toFixed(1)}% (${media.packetsLost} of ${total})`}
                explanation="Packets that never arrived, since the call started. Audio can usually hide losing a few percent."
            />
        </>
    );
}
