/** One measurement. Opening it explains what it means. */
export function StatRow({ label, value, explanation }: { label: string; value: string | null; explanation: string }) {
    return (
        <details className="group">
            <summary className="flex justify-between gap-4 cursor-pointer list-none hover:bg-white/10">
                <span className="opacity-70 shrink-0 group-open:underline">{label}</span>
                <span className="text-right break-all">{value ?? "not reported"}</span>
            </summary>
            <p className="opacity-80 pl-3 my-1 border-l-2 border-white/40">{explanation}</p>
        </details>
    );
}
