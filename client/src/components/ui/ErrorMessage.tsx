interface ErrorMessageProps {
    message: string;
}

export function ErrorMessage({ message }: ErrorMessageProps) {
    if (!message) return null;
    return (
        <div className="flex items-center gap-2 text-danger p-2 bevel-inset bg-danger/5">
            <span className="text-sm font-small-pixel">{message}</span>
        </div>
    );
}
