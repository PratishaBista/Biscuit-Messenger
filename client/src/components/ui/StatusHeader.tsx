interface StatusHeaderProps {
    title: string;
    subtitle: string;
}

export function StatusHeader({ title, subtitle }: StatusHeaderProps) {
    return (
        <div className="text-center space-y-4">
            <h1 className="text-2xl text-text-main">{title}</h1>
            <p className="text-text-muted text-sm font-small-pixel uppercase">{subtitle}</p>
        </div>
    );
}
