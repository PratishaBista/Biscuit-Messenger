import type { ReactNode } from "react";

interface FormFieldProps {
    label: string | ReactNode;
    error?: string;
    children: ReactNode;
    className?: string;
}

export function FormField({ label, error, children, className = "space-y-1" }: FormFieldProps) {
    return (
        <div className={className}>
            <label className="text-xs font-bold text-text-muted uppercase tracking-wider block font-small-pixel">
                {label}
            </label>
            {children}
            {error && (
                <p className="text-danger text-[10px] mt-1 font-small-pixel uppercase">
                    {error}
                </p>
            )}
        </div>
    );
}
